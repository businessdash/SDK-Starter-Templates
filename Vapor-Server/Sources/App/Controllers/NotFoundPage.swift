import Vapor

/// A page for an address this site doesn't have, in place of Vapor's JSON
/// error. `/api/` addresses keep the JSON, which is what apps expect.
struct NotFoundPage: AsyncMiddleware {
    struct Context: Content {
        let configured: Bool
    }

    func respond(to request: Request, chainingTo next: any AsyncResponder) async throws -> Response {
        do {
            return try await next.respond(to: request)
        } catch let error as any AbortError
            where error.status == .notFound && request.method == .GET && !request.url.path.hasPrefix("/api/") {
            let page = try await request.view.render("not-found", Context(configured: request.application.bdConfigured))
            let response = try await page.encodeResponse(for: request)
            response.status = .notFound
            return response
        }
    }
}
