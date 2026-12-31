import Leaf
import NIOConcurrencyHelpers
import Vapor

/// The business's name and logos, as the dashboard has them.
struct BdBranding: Codable, Sendable, Equatable {
    var siteName: String?
    var orgName: String?
    /// The website's logo (Site Builder).
    var logoUrl: String?
    var faviconUrl: String?
    /// The organization's square picture (Settings → Organization).
    var orgIcon: String?
    /// The company profile's logo.
    var companyLogoUrl: String?

    var name: String { orgName ?? siteName ?? "Logo" }

    /// Where a logo is, or the nearest thing to it when that one isn't set.
    /// Only https: a logo shouldn't be changeable on the way.
    func url(_ kind: String) -> String? {
        let order = switch kind {
        case "app": [orgIcon, faviconUrl, companyLogoUrl, logoUrl]
        case "website": [logoUrl, companyLogoUrl, orgIcon]
        default: [companyLogoUrl, logoUrl, orgIcon]
        }
        return order.compactMap { $0 }.first {
            guard let url = URL(string: $0) else { return false }
            return url.scheme?.lowercased() == "https" && url.host?.isEmpty == false
        }
    }
}

extension BdClient {
    func branding() async throws -> BdBranding { try await get("sites/\(siteID)/branding") }
}

extension Request {
    private struct BrandingKey: StorageKey { typealias Value = BdBranding }

    /// Read by `BrandingMiddleware` before the page is drawn.
    fileprivate(set) var branding: BdBranding? {
        get { storage[BrandingKey.self] }
        set { storage[BrandingKey.self] = newValue }
    }
}

/// Reads the logos before a page is drawn, for `#bdLogo`: a Leaf tag can't
/// wait for one. Through the cache, so it's one request every BD_CACHE_TTL
/// seconds, and a new logo shows within that with no deploy.
struct BrandingMiddleware: AsyncMiddleware {
    func respond(to request: Request, chainingTo next: any AsyncResponder) async throws -> Response {
        if request.method == .GET, !request.url.path.hasPrefix("/api/"), let bd = request.bd {
            request.branding = await request.bdCache.fetch(
                "branding", tags: ["bd:marketing"], fallback: BdBranding()
            ) { try await bd.branding() }
        }
        return try await next.respond(to: request)
    }
}

/// The business's own logo in a Leaf view, or the text until there is one:
///
///     #bdLogo("company", "Your Business")
///
/// `app` is the square one, `company` the company profile's, `website` this site's.
struct BdLogoTag: UnsafeUnescapedLeafTag {
    func render(_ ctx: LeafContext) throws -> LeafData {
        try ctx.requireParameterCount(2)
        let kind = ctx.parameters[0].string ?? "company"
        let text = ctx.parameters[1].string ?? ""
        return .string(Self.html(ctx.request?.branding, kind: kind, text: text))
    }

    static func html(_ branding: BdBranding?, kind: String, text: String) -> String {
        guard let branding, let url = branding.url(kind) else { return text.htmlEscaped() }
        return #"<img class="bd-logo" src="\#(url.htmlEscaped())" alt="\#(branding.name.htmlEscaped())" height="32">"#
    }
}
