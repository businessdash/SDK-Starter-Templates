import Foundation
import Testing

@testable import BusinessDashKit

/// The dashboard as the cache sees it: which logos there are, and the pictures.
private final class Dashboard: BdTransport, @unchecked Sendable {
    private let lock = NSLock()
    private var _branding: String? = "{}"
    private var _pictures: [String: String] = [:]
    private var _asked: [String] = []

    var branding: String? {
        get { lock.withLock { _branding } }
        set { lock.withLock { _branding = newValue } }
    }
    var pictures: [String: String] {
        get { lock.withLock { _pictures } }
        set { lock.withLock { _pictures = newValue } }
    }
    /// Every request, in order: "branding", or a picture's address and answer.
    var asked: [String] { lock.withLock { _asked } }

    func send(_ request: URLRequest) async throws -> (Data, Int) {
        lock.withLock { _asked.append("branding") }
        guard let branding else { throw URLError(.notConnectedToInternet) }
        return (Data(branding.utf8), 200)
    }

    /// Answers like a file host: the picture's text is its ETag too.
    func download(_ request: URLRequest) async throws -> (Data, URLResponse) {
        let url = request.url!
        let picture = pictures[url.absoluteString]
        let status = picture == nil ? 404 : request.value(forHTTPHeaderField: "If-None-Match") == picture ? 304 : 200
        lock.withLock { _asked.append("\(url.lastPathComponent) \(status)") }
        let response = HTTPURLResponse(
            url: url, statusCode: status, httpVersion: nil,
            headerFields: ["Content-Type": "image/png", "ETag": picture ?? ""]
        )!
        return (status == 200 ? Data((picture ?? "").utf8) : Data(), response)
    }
}

@Suite("Logo cache")
struct LogoCacheTests {
    private let dashboard = Dashboard()
    private let directory = FileManager.default.temporaryDirectory.appending(path: "logos-\(UUID().uuidString)")

    private var client: BdClient {
        BdClient(host: URL(string: "https://bd.test")!, publishableKey: "pk_test", siteID: "site-1", transport: dashboard)
    }

    private func cache() -> BdLogoCache {
        BdLogoCache(directory: directory) { [dashboard] in try await dashboard.download($0) }
    }

    private func shown(_ logo: BdLogoKind, _ cache: BdLogoCache) -> String? {
        cache.data(for: logo, siteID: "site-1").map { String(decoding: $0, as: UTF8.self) }
    }

    @Test("a logo changed in the dashboard replaces the one kept")
    func changes() async {
        dashboard.branding = #"{"orgIcon":"https://f.test/a.png","companyLogoUrl":"https://f.test/wide.png"}"#
        dashboard.pictures = ["https://f.test/a.png": "old", "https://f.test/wide.png": "wide", "https://f.test/b.png": "new"]
        let cache = cache()
        #expect(await cache.refresh(client))
        #expect(shown(.app, cache) == "old")
        #expect(shown(.company, cache) == "wide")

        dashboard.branding = #"{"orgIcon":"https://f.test/b.png","companyLogoUrl":"https://f.test/wide.png"}"#
        #expect(await cache.refresh(client, ifOlderThan: 0))
        #expect(shown(.app, cache) == "new")
        // The old picture is gone from the disk: two logos and the index.
        let files = try? FileManager.default.contentsOfDirectory(atPath: directory.appending(path: "site-1").path)
        #expect(files?.count == 3)
    }

    @Test("a new picture at the same address is noticed; an unchanged one isn't downloaded again")
    func sameAddress() async {
        dashboard.branding = #"{"orgIcon":"https://f.test/a.png"}"#
        dashboard.pictures = ["https://f.test/a.png": "one"]
        let cache = cache()
        await cache.refresh(client)
        #expect(await cache.refresh(client, ifOlderThan: 0) == false)
        dashboard.pictures = ["https://f.test/a.png": "two"]
        #expect(await cache.refresh(client, ifOlderThan: 0))
        #expect(shown(.app, cache) == "two")
        #expect(dashboard.asked == ["branding", "a.png 200", "branding", "a.png 304", "branding", "a.png 200"])
    }

    @Test("with no connection the last logo stays, on a fresh launch too")
    func offline() async {
        dashboard.branding = #"{"orgIcon":"https://f.test/a.png","orgName":"Acme"}"#
        dashboard.pictures = ["https://f.test/a.png": "kept"]
        await cache().refresh(client)
        dashboard.branding = nil
        let relaunched = cache()
        #expect(shown(.app, relaunched) == "kept")
        #expect(await relaunched.refresh(client, ifOlderThan: 0) == false)
        #expect(shown(.app, relaunched) == "kept")
        #expect(relaunched.branding(siteID: "site-1")?.name == "Acme")
    }

    @Test("a new logo that can't be downloaded leaves the old one, and is tried again")
    func missingPicture() async {
        dashboard.branding = #"{"orgIcon":"https://f.test/a.png"}"#
        dashboard.pictures = ["https://f.test/a.png": "old"]
        let cache = cache()
        await cache.refresh(client)
        dashboard.branding = #"{"orgIcon":"https://f.test/b.png"}"#
        #expect(await cache.refresh(client, ifOlderThan: 0) == false)
        #expect(shown(.app, cache) == "old")
        dashboard.pictures["https://f.test/b.png"] = "new"
        #expect(await cache.refresh(client, ifOlderThan: 0))
        #expect(shown(.app, cache) == "new")
    }

    @Test("a logo removed in the dashboard goes")
    func removed() async {
        dashboard.branding = #"{"orgIcon":"https://f.test/a.png"}"#
        dashboard.pictures = ["https://f.test/a.png": "old"]
        let cache = cache()
        await cache.refresh(client)
        dashboard.branding = #"{"orgIcon":null}"#
        #expect(await cache.refresh(client, ifOlderThan: 0))
        #expect(shown(.app, cache) == nil)
    }

    @Test("checks within the interval, and many at once, are one request")
    func oneRequest() async {
        dashboard.branding = #"{"orgIcon":"https://f.test/a.png"}"#
        dashboard.pictures = ["https://f.test/a.png": "one"]
        let cache = cache()
        let client = client
        await withTaskGroup(of: Void.self) { group in
            for _ in 0..<8 { group.addTask { await cache.refresh(client) } }
        }
        await cache.refresh(client)
        #expect(dashboard.asked == ["branding", "a.png 200"])
    }

    @Test("each logo falls back to the nearest one; only https counts")
    func fallbacks() {
        let one = BdBranding(logoUrl: "https://f.test/site.png", faviconUrl: "https://f.test/fav.png", orgIcon: "http://f.test/x.png")
        #expect(one.url(for: .app)?.lastPathComponent == "fav.png")
        #expect(one.url(for: .company)?.lastPathComponent == "site.png")
        #expect(BdBranding(orgIcon: "/api/f/x.png").url(for: .app) == nil)
    }
}
