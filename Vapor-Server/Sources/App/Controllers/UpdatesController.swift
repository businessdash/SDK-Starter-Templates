import Vapor

/// The business's updates: its Google Business Profile posts and any written
/// in the dashboard. They come with the home page's bundle, so this page makes
/// no call of its own.
///
///     GET /updates
///
/// The rules are `Updates` (`Sources/App/Bd/Updates.swift`).
enum UpdatesController {
    static func page(req: Request) async throws -> View {
        guard let bd = req.bd else {
            return try await req.view.render("updates", UpdatesContext(configured: false, cards: []))
        }
        // Null when BD can't be reached, which reads as no updates.
        let bundle = await req.bdCache.fetch("marketing:home", tags: ["bd:marketing"], fallback: JSONValue.null) {
            try await bd.pageBundle()
        }
        return try await req.view.render("updates", UpdatesContext(configured: true, cards: Updates.cards(bundle)))
    }
}

struct UpdatesContext: Content {
    let configured: Bool
    let cards: [UpdateCard]
}
