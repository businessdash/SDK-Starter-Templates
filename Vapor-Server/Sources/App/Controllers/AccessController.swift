import Vapor

/// Two more of the JS SDK's `createAuthHandler` routes, in Swift, so its
/// `createBetaSignup` and `<bd-logo>` work on this site's pages:
///
///     GET  /api/bd-auth/access/{program}   a beta or waitlist, and where the customer stands
///     POST /api/bd-auth/access/{program}   { role?, note? } → applies for the signed-in customer
///     GET  /api/bd-auth/branding           the business's logos
///
/// The session comes from the httpOnly cookie. POSTs must be JSON, which a
/// cross-site form can't send without a CORS preflight.
enum AccessController {
    static func show(req: Request) async throws -> Response {
        guard let bd = req.bd, let key = req.parameters.get("program") else { return unavailable }
        return answer(await bd.access.program(key, session: session(req)))
    }

    static func apply(req: Request) async throws -> Response {
        guard let bd = req.bd, let key = req.parameters.get("program") else { return unavailable }
        guard let type = req.headers.contentType, type.type == "application", type.subType == "json" else {
            return AccountController.problem(.unsupportedMediaType, "unsupported_media_type", "Send JSON.")
        }
        guard let token = session(req) else {
            return AccountController.problem(.unauthorized, "session_required", "Sign in before applying.")
        }
        guard let input = try? req.content.decode(JSONValue.self), case .object = input else {
            return AccountController.problem(.badRequest, "invalid_json", "Check the form and try again.")
        }
        return answer(await bd.access.apply(
            to: key, session: token, role: input.string("role"), note: input.string("note"),
            source: input.string("source"), device: input.string("device"), locale: input.string("locale")
        ))
    }

    static func branding(req: Request) async throws -> Response {
        guard let bd = req.bd else { return unavailable }
        let branding = await req.bdCache.fetch("branding", tags: ["bd:marketing"], fallback: BdBranding()) {
            try await bd.branding()
        }
        guard branding != BdBranding() else { return unavailable }
        let response = Response(status: .ok)
        try response.content.encode(branding, as: .json)
        response.headers.replaceOrAdd(name: .cacheControl, value: "private, max-age=60")
        return response
    }

    private static func session(_ req: Request) -> String? {
        req.cookies[AccountController.sessionCookie]?.string.nilIfEmpty
    }

    private static var unavailable: Response {
        AccountController.problem(.serviceUnavailable, "unavailable", BdAccess.unavailable)
    }

    private static func answer(_ answer: AccountController.CustomerAnswer) -> Response {
        switch answer {
        case .answered(let body), .signedIn(_, _, let body):
            AccountController.json(.ok, body)
        case .refused(let status, let code, let message):
            AccountController.problem(HTTPResponseStatus(statusCode: status), code, message)
        }
    }
}
