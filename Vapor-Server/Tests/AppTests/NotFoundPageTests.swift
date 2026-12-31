import Testing
import Vapor
import VaporTesting
@testable import App

struct NotFoundPageTests {
    @Test func anUnknownAddressGetsAPage() async throws {
        try await withApp(configure: configure) { app in
            for path in ["no-such-page", "services/roofing/nowhere"] {
                try await app.testing().test(.GET, path) { res in
                    #expect(res.status == .notFound)
                    #expect(res.headers.contentType == .html)
                    #expect(res.body.string.contains("<h1>Page not found</h1>"))
                    #expect(res.body.string.contains("site-header"))
                }
            }
        }
    }

    @Test func appsKeepTheirJSON() async throws {
        try await withApp(configure: configure) { app in
            try await app.testing().test(.GET, "api/nothing") { res in
                #expect(res.status == .notFound)
                #expect(res.headers.contentType == .json)
            }
        }
    }
}
