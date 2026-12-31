import Leaf
import Vapor

public func configure(_ app: Application) async throws {
    app.middleware.use(FileMiddleware(publicDirectory: app.directory.publicDirectory))
    app.views.use(.leaf)
    app.leaf.tags["bdLogo"] = BdLogoTag()
    app.leaf.tags["bdWrappedImage"] = BdWrappedImageTag()
    app.middleware.use(BrandingMiddleware())
    app.middleware.use(NotFoundPage())

    // Nil when BD isn't configured. That is a supported state, not an
    // error: every page falls back to local copy, so `swift run` on a fresh
    // clone serves a complete site with no credentials at all.
    app.bd = BdClient.make(app: app)

    app.paywallMemory = PaywallMemory()

    if app.bd == nil {
        app.logger.notice("BD is not configured — rendering local fallback content.")
    }

    try routes(app)
}
