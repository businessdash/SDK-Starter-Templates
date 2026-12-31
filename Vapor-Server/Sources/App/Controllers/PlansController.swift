import Foundation
import Vapor

/// The plans, buying one, and the members page.
enum PlansController {
    private static let failed = "We couldn't start your checkout. Please try again in a minute."

    static func page(req: Request) async throws -> Response {
        try await render(req, billing: req.query[String.self, at: "billing"])
    }

    /// `POST /subscriptions/:id/checkout`: off to pay, as the signed-in customer.
    static func checkout(req: Request) async throws -> Response {
        struct Choice: Content {
            var priceId: String?
            var billing: String?
        }
        guard AccountController.fromThisSite(req) else {
            return AccountController.problem(.forbidden, "forbidden", "Forbidden.")
        }
        let choice = (try? req.content.decode(Choice.self)) ?? Choice()
        let yearly = choice.billing == "year"
        let here = "/subscriptions" + (yearly ? "?billing=year" : "")
        let signIn = req.redirect(to: "/my-account?next=\(here.queryEscaped)")

        guard let token = req.cookies[AccountController.sessionCookie]?.string.nilIfEmpty else { return signIn }
        guard let bd = req.bd, let id = req.parameters.get("id") else {
            return try await render(req, billing: choice.billing, error: failed)
        }
        let back = bd.origin + here + (yearly ? "&" : "?") + "status="
        do {
            // Business Dash checks both ids, and takes the amount from the plan.
            let session = try await bd.startPlanCheckout(id, PlanCheckout(
                priceId: choice.priceId?.nilIfEmpty, successUrl: back + "success", cancelUrl: back + "cancelled"
            ), session: token)
            return req.redirect(to: session.stripeUrl)
        } catch BdError.http(status: 401, _, _) {
            return signIn
        } catch BdError.http(let status, _, let message?) where status < 500 {
            // A plan already held: Business Dash says why in words the customer can act on.
            return try await render(req, billing: choice.billing, error: message)
        } catch {
            req.logger.report(error: error)
            return try await render(req, billing: choice.billing, error: failed)
        }
    }

    /// Only customers with a plan get this far: see `Paywall()` in routes.swift.
    static func members(req: Request) async throws -> View {
        try await req.view.render("members", MembersContext(configured: req.application.bdConfigured))
    }

    private static func render(_ req: Request, billing: String?, error: String? = nil) async throws -> Response {
        let page = await published(req).map { PlanPage($0, period: billing) }
        let status = req.query[String.self, at: "status"]
        let response = try await req.view.render("subscriptions", PlansContext(
            configured: req.application.bdConfigured,
            page: page,
            compare: page.map(compare) ?? [],
            paid: status == "success",
            cancelled: status == "cancelled",
            error: error,
            cartCount: await CartVisitor.itemCount(req)
        )).encodeResponse(for: req)
        if error != nil { response.status = .unprocessableEntity }
        return response
    }

    /// "Compare plans": a row per feature. Empty with fewer than two plans to compare.
    private static func compare(_ page: PlanPage) -> [PlansContext.CompareRow] {
        guard page.plans.filter({ !$0.features.isEmpty }).count > 1 else { return [] }
        return page.comparison.map { row in
            .init(text: row.text, cells: page.plans.map { plan in
                guard let feature = plan.features.first(where: { $0.text == row.text }) else { return "no" }
                return feature.comingSoon ? "soon" : "yes"
            })
        }
    }

    /// The plans for sale: none before the first is published or without keys,
    /// nil when Business Dash didn't answer.
    private static func published(_ req: Request) async -> [SubscriptionPlan]? {
        guard let bd = req.bd else { return [] }
        return await req.bdCache.fetch(
            "subscriptions", tags: ["bd:subscriptions"], fallback: [SubscriptionPlan]?.none,
            // "No plans" isn't kept, so the first one published shows straight away.
            keep: { $0?.isEmpty == false }
        ) { try await bd.subscriptions().items }
    }
}

struct PlansContext: Content {
    let configured: Bool
    /// Nil when the plans couldn't be read.
    let page: PlanPage?
    let compare: [CompareRow]
    let paid: Bool
    let cancelled: Bool
    let error: String?
    /// For the store bar.
    let cartCount: Int

    struct CompareRow: Content {
        let text: String
        /// "yes", "soon" or "no" for each plan, in the plans' order.
        let cells: [String]
    }
}

struct MembersContext: Content {
    let configured: Bool
}
