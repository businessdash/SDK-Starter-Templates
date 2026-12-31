import Vapor

enum PageController {
    static func home(req: Request) async throws -> View {
        let contactForm = await FormPage.render(FormRoutes.contactSlug, bd: req.bd, options: .init(submitLabel: "Send"))
        guard let bd = req.bd else {
            var context = HomeContext.fallback
            context.contactForm = contactForm
            return try await req.view.render("home", context)
        }

        let bundle = await req.bdCache.fetch(
            "marketing:home", tags: ["bd:marketing"], fallback: JSONValue.null
        ) { try await bd.pageBundle() }

        let products = await req.bdCache.fetch(
            "storefront:featured", tags: ["bd:storefront"], fallback: [Product]()
        ) { try await bd.products(limit: 6).products }

        return try await req.view.render("home", HomeContext(
            configured: req.application.bdConfigured,
            headline: bundle.string("sections", "hero", "data", "headline") ?? HomeContext.fallback.headline,
            subhead: bundle.string("sections", "hero", "data", "subheadline") ?? HomeContext.fallback.subhead,
            ctaText: bundle.string("sections", "hero", "data", "ctaText") ?? HomeContext.fallback.ctaText,
            ctaLink: bundle.string("sections", "hero", "data", "ctaLink") ?? HomeContext.fallback.ctaLink,
            aboutTitle: bundle.string("sections", "about", "data", "heading") ?? HomeContext.fallback.aboutTitle,
            aboutBody: bundle.string("sections", "about", "data", "body") ?? HomeContext.fallback.aboutBody,
            servicesTitle: bundle.string("sections", "services", "data", "heading") ?? HomeContext.fallback.servicesTitle,
            products: products.map(ProductCard.init),
            contactForm: contactForm
        ))
    }

    // The blog is BlogController.

    // The reviews are ReviewsController.

    // The plans are PlansController.

    /// The relational custom-database demo. Reads come from the data-model
    /// API; creates go through the generated form (there is no direct
    /// row-insert API for consumers, which keeps validation on the platform).
    static func todos(req: Request) async throws -> View {
        let todos: [DataModelRecord] = await withBd(req, fallback: []) { bd in
            await req.bdCache.fetch("data-model:todos", tags: ["bd:data-model"], fallback: []) {
                try await bd.allRecords(object: "todos")
            }
        }

        return try await req.view.render("todos", TodosContext(
            configured: req.application.bdConfigured,
            todos: todos.map { TodoRow(title: $0.string("title") ?? "", notes: $0.string("notes") ?? "", done: $0.bool("done") ?? false) }
        ))
    }

    static func services(req: Request) async throws -> View {
        let variants: JSONValue = await withBd(req, fallback: .null) { bd in
            await req.bdCache.fetch("parallel:variants", tags: ["bd:parallel-pages"], fallback: .null) {
                try await bd.parallelVariants("service-area")
            }
        }

        let rows = (variants["variants"]?.arrayValue ?? []).compactMap { variant -> ServiceRow? in
            guard
                let service = variant.string("service") ?? variant.string("params", "service"),
                let area = variant.string("area") ?? variant.string("params", "area")
            else { return nil }
            return ServiceRow(service: service, area: area, label: variant.string("label") ?? "\(service) in \(area)")
        }

        return try await req.view.render("services", ServicesContext(
            configured: req.application.bdConfigured, variants: rows
        ))
    }

    static func serviceArea(req: Request) async throws -> View {
        guard
            let bd = req.bd,
            let service = req.parameters.get("service"),
            let area = req.parameters.get("area")
        else { throw Abort(.notFound) }

        let page = await req.bdCache.fetch(
            "parallel:\(service):\(area)", tags: ["bd:parallel-pages"], fallback: JSONValue.null
        ) { try await bd.renderParallelPage("service-area", params: ["service": service, "area": area]) }

        guard case .object = page else { throw Abort(.notFound) }

        // The body is the page's section as set up in bd.config.ts: a heading
        // and items, or HTML.
        func readable(_ slug: String) -> String { slug.replacingOccurrences(of: "-", with: " ").capitalized }
        let heading = page.string("heading") ?? "\(readable(service)) in \(readable(area))"
        let items = page["body", "items"]?.arrayValue ?? []
        return try await req.view.render("service-area", ServiceAreaContext(
            configured: req.application.bdConfigured,
            title: page.string("meta", "title") ?? heading,
            heading: heading,
            html: PostHtml.safe(page.string("html") ?? page.string("body")),
            items: items.map {
                .init(name: $0.string("type") ?? $0.string("title"), about: $0.string("description"))
            }
        ))
    }

    /// Runs `work` when BD is configured, otherwise returns `fallback`.
    /// Keeps every handler above free of the same three-line guard.
    private static func withBd<T: Sendable>(
        _ req: Request,
        fallback: T,
        _ work: (BdClient) async -> T
    ) async -> T {
        guard let bd = req.bd else { return fallback }
        return await work(bd)
    }
}
