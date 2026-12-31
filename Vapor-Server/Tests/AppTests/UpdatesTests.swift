import Foundation
import Testing
import Vapor
import VaporTesting
@testable import App

/// Answers the home page's bundle, or every call with one failing status, and
/// counts the calls.
private final class BundleBd: Client, @unchecked Sendable {
    let eventLoop: any EventLoop = MultiThreadedEventLoopGroup.singleton.any()
    private let lock = NSLock()
    private let bundle: String
    private let failure: HTTPStatus?
    private var paths: [String] = []

    init(bundle: String = "{}", failure: HTTPStatus? = nil) {
        self.bundle = bundle
        self.failure = failure
    }

    var calls: [String] { lock.withLock { paths } }

    func delegating(to eventLoop: any EventLoop) -> any Client { self }

    func send(_ request: ClientRequest) -> EventLoopFuture<ClientResponse> {
        let path = request.url.path.replacingOccurrences(of: "/api/package/v1/", with: "")
        lock.withLock { paths.append(path) }
        let (status, json): (HTTPStatus, String) = if let failure {
            (failure, #"{"message":"down"}"#)
        } else if path.hasSuffix("marketing/bundle") {
            (.ok, bundle)
        } else {
            (.notFound, "{}")
        }
        var headers = HTTPHeaders()
        headers.contentType = .json
        return eventLoop.makeSucceededFuture(ClientResponse(status: status, headers: headers, body: ByteBuffer(string: json)))
    }
}

private let hostile = #"<script>alert(1)</script>"'"#

/// /updates against a stand-in for BD.
struct UpdatesTests {
    /// The page, with `bd` standing in for BD, or with no BD at all.
    private func get(_ bd: BundleBd?) async throws -> (status: HTTPStatus, html: String) {
        try await withApp(configure: configure) { app in
            if let bd {
                app.bd = BdClient(baseURL: "https://bd.test/api/package/v1", apiKey: "bd_secret_do_not_show", siteID: "site", origin: "http://localhost", http: bd)
            }
            let res = try await app.testing().sendRequest(.GET, "/updates")
            return (res.status, res.body.string)
        }
    }

    private func bundle(_ updates: String) -> String {
        #"{"sections":{},"updates":\#(updates)}"#
    }

    @Test func listsEachUpdate() async throws {
        let bd = BundleBd(bundle: bundle(#"""
        {"items":[
          {"id":"u1","kind":"offer","title":"Half off gutters","body":"All week.\nCall us.",
           "link":"https://g.page/r/example","imageUrl":"https://img.example/gutters.jpg","images":[],
           "postedAt":"2026-12-01T10:00:00.000Z",
           "startsAt":"2026-12-01T00:00:00.000Z","endsAt":"2026-12-24T00:00:00.000Z"},
          {"id":"u2","kind":"update","title":null,"body":"Open late on Fridays.",
           "link":"/store","imageUrl":null,"images":["https://img.example/late.jpg"],
           "postedAt":null,"startsAt":null,"endsAt":null}
        ]}
        """#))
        let (status, html) = try await get(bd)
        #expect(status == .ok)
        for part in [
            "<title>Updates</title>",
            "class=\"site-header\"",
            "<a href=\"/updates\">Updates</a>",
            "/bd-updates.css",
            "News, offers and events",
            "<h2 class=\"update-card__title\">Half off gutters</h2>",
            "All week.\nCall us.",
            "Open late on Fridays.",
            "<span class=\"bd-badge\">Offer</span>",
            "<span>Dec 1, 2026</span>",
            "Dec 1, 2026 to Dec 24, 2026",
            "src=\"https://img.example/gutters.jpg\"",
            "src=\"https://img.example/late.jpg\"",
            "loading=\"lazy\"",
            "href=\"https://g.page/r/example\" target=\"_blank\" rel=\"noopener noreferrer\"",
            "<a class=\"update-card__link\" href=\"/store\">Read more</a>",
        ] {
            #expect(html.contains(part), "no \(part)")
        }
        #expect(!html.contains(">Update</span>"))
        #expect(!html.contains("bd-empty"))
        #expect(!html.contains("Not connected to BD."))
        // One bundle call for the whole page. The header's logo is the layout's own call.
        #expect(bd.calls.filter { $0.hasSuffix("marketing/bundle") }.count == 1, "\(bd.calls)")
    }

    @Test(arguments: ["null", #"{"items":[]}"#])
    func saysSoWhenThereAreNone(updates: String) async throws {
        let (status, html) = try await get(BundleBd(bundle: bundle(updates)))
        #expect(status == .ok)
        #expect(html.contains("No updates posted yet."))
        #expect(html.contains("class=\"site-header\""))
        #expect(!html.contains("update-card"))
    }

    @Test func drawsWhileBdIsDown() async throws {
        let (status, html) = try await get(BundleBd(failure: .internalServerError))
        #expect(status == .ok)
        #expect(html.contains("class=\"site-header\""))
        #expect(html.contains("No updates posted yet."))
        #expect(!html.contains("bd_secret_do_not_show"))
        #expect(!html.contains("Not connected to BD."))
    }

    @Test func drawsWithoutCredentials() async throws {
        let (status, html) = try await get(nil)
        #expect(status == .ok)
        #expect(html.contains("Not connected to BD."))
        #expect(html.contains("class=\"site-header\""))
        #expect(html.contains("Updates aren't connected yet."))
        #expect(html.contains("</html>"))
    }

    /// Everything in an update was typed by someone. It's text here, never markup.
    @Test func anUpdateIsText() async throws {
        let h = try String(decoding: JSONEncoder().encode(hostile), as: UTF8.self)
        let bd = BundleBd(bundle: bundle("""
        {"items":[{"id":\(h),"kind":\(h),"title":\(h),"body":\(h),"link":"javascript:alert(1)",
          "imageUrl":"javascript:alert(1)","images":["data:image/svg+xml,<svg onload=alert(1)>"],
          "postedAt":\(h),"startsAt":\(h),"endsAt":\(h)}]}
        """))
        let (_, html) = try await get(bd)
        #expect(!html.contains("<script>alert"))
        #expect(!html.contains("javascript:"))
        #expect(!html.contains("data:image"))
        #expect(!html.contains("\"\"'"))
        #expect(html.contains("<p class=\"update-card__text\">&lt;script&gt;alert(1)&lt;/script&gt;"))
        #expect(!html.contains("update-card__img"))
        #expect(!html.contains("update-card__link"))
        #expect(!html.contains("update-card__runs"))
    }

    @Test func theRules() {
        #expect(Updates.kind("EVENT") == "Event")
        #expect(Updates.kind(" Update ") == nil)
        #expect(Updates.runs(starts: "2026-12-05", ends: nil) == "From Dec 5, 2026")
        #expect(Updates.runs(starts: nil, ends: "2026-12-05") == "Until Dec 5, 2026")
        #expect(Updates.runs(starts: "2026-12-05T09:00:00Z", ends: "2026-12-05T17:00:00Z") == "Dec 5, 2026")
        #expect(Updates.runs(starts: "soon", ends: nil) == nil)
        for bad in ["javascript:alert(1)", "//evil.example", "data:text/html,x", " "] {
            #expect(Updates.link(bad) == nil, "\(bad)")
        }
        #expect(Updates.link("https://g.page/x")?.external == true)
        #expect(Updates.link("/store")?.external == false)
    }
}
