import Foundation
import Testing
import Vapor
@testable import App

private let answer = #"{"program":{"key":"my-beta","name":"My beta","isOpen":true,"roles":[]},"standing":{"status":"pending"}}"#

/// Beta sign-up and the business's logo, through this site's own routes.
struct AccessTests {
    /// The whole app with a stand-in for BD.
    private func ask(
        _ stub: StubClient?, _ method: HTTPMethod, _ path: String, body: String? = nil, headers: HTTPHeaders = [:]
    ) async throws -> (HTTPResponseStatus, String) {
        let app = try await Application.make(.testing)
        do {
            try await configure(app)
            app.bd = stub?.bdClient
            let request = Request(
                application: app, method: method, url: URI(string: path), headers: headers,
                collectedBody: body.map { ByteBuffer(string: $0) }, on: app.eventLoopGroup.next()
            )
            let response = try await app.responder.respond(to: request).get()
            let text = try await response.body.collect(on: request.eventLoop).get().map { String(buffer: $0) } ?? ""
            try await app.asyncShutdown()
            return (response.status, text)
        } catch {
            try? await app.asyncShutdown()
            throw error
        }
    }

    private let signedIn: HTTPHeaders = ["Cookie": "bd_session=tok", "Content-Type": "application/json"]

    @Test func readsAProgram() async throws {
        let stub = StubClient(json: answer)
        let (status, body) = try await ask(stub, .GET, "/api/bd-auth/access/my-beta")
        #expect(status == .ok)
        #expect(body.contains("My beta"))
        let sent = try #require(stub.requests.first)
        #expect(sent.url.path == "/api/package/v1/auth/access/my-beta")
        #expect(sent.headers.first(name: "x-bd-session") == nil)
    }

    @Test func appliesWithTheCustomersSession() async throws {
        let stub = StubClient(json: answer)
        let (status, _) = try await ask(
            stub, .POST, "/api/bd-auth/access/my-beta", body: #"{"role":"tester","note":"Hello","other":"x"}"#, headers: signedIn
        )
        #expect(status == .ok)
        let sent = try #require(stub.requests.first)
        #expect(sent.headers.first(name: "x-bd-session") == "tok")
        let body = try #require(sent.body.map { String(buffer: $0) })
        #expect(try JSONDecoder().decode([String: String].self, from: Data(body.utf8)) == ["role": "tester", "note": "Hello"])
    }

    @Test func applyingNeedsASessionAndJSON() async throws {
        let stub = StubClient(json: answer)
        #expect(try await ask(stub, .POST, "/api/bd-auth/access/b", body: "{}", headers: ["Content-Type": "application/json"]).0 == .unauthorized)
        #expect(try await ask(stub, .POST, "/api/bd-auth/access/b", body: "role=x", headers: ["Cookie": "bd_session=tok"]).0 == .unsupportedMediaType)
        #expect(stub.requests.isEmpty)
    }

    @Test func notSetUpSaysSo() async throws {
        #expect(try await ask(nil, .GET, "/api/bd-auth/access/b").0 == .serviceUnavailable)
        #expect(try await ask(nil, .GET, "/api/bd-auth/branding").0 == .serviceUnavailable)
    }

    @Test func thePageShowsTheBusinesssLogo() async throws {
        let stub = StubClient(json: #"{"orgName":"Acme & Sons","companyLogoUrl":"https://f.test/a.png"}"#)
        let (status, page) = try await ask(stub, .GET, "/reviews")
        #expect(status == .ok)
        #expect(page.contains(#"<img class="bd-logo" src="https://f.test/a.png" alt="Acme &amp; Sons""#))
        #expect(try await ask(nil, .GET, "/reviews").1.contains(#"<a class="brand" href="/">BD Vapor starter</a>"#))
    }

    @Test func aLogoFallsBackToTheNearestOne() {
        let branding = BdBranding(logoUrl: "https://f.test/site.png", companyLogoUrl: "http://f.test/plain.png")
        #expect(branding.url("company") == "https://f.test/site.png")
        #expect(BdBranding().url("app") == nil)
        #expect(BdLogoTag.html(nil, kind: "app", text: "A <b>") == "A &lt;b&gt;")
    }
}
