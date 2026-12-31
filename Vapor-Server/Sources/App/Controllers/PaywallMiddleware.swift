import Vapor

/// Keeps a group of routes for customers with a plan:
///
///     app.grouped(Paywall("pro"))   // the plan's key or id
///     app.grouped(Paywall())        // any plan
///
/// The route doesn't run at all for someone who can't see it.
struct Paywall: AsyncMiddleware {
    let name: String?

    init(_ name: String? = nil) { self.name = name }

    func respond(to request: Request, chainingTo next: any AsyncResponder) async throws -> Response {
        let access = await request.paywallAccess(name)
        let response: Response
        if access.allowed {
            response = try await next.respond(to: request)
        } else if access.reason == .unavailable {
            // Not to the plans page: they may already have paid.
            response = try await request.view.render("paywall-unavailable", PaywallContext(
                configured: request.application.bdConfigured, access: access
            )).encodeResponse(for: request)
            response.status = .serviceUnavailable
        } else {
            response = request.redirect(to: access.href ?? PaywallAccess.plansPath)
        }
        response.headers.replaceOrAdd(name: .cacheControl, value: "no-store")
        return response
    }
}

struct PaywallContext: Content {
    let configured: Bool
    let access: PaywallAccess
}
