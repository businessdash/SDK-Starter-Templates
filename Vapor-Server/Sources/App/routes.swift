import Vapor

func routes(_ app: Application) throws {
    // ── Pages ──────────────────────────────────────────────────────────────
    app.get(use: PageController.home)
    app.get("blog", use: BlogController.index)
    app.get("blog", ":slug", use: BlogController.show)
    // Like and comment, for signed-in customers (JSON, from the post's elements).
    app.on(.POST, "blog", ":slug", "like", body: .collect(maxSize: "4kb"), use: BlogController.like)
    app.on(.POST, "blog", ":slug", "comment", body: .collect(maxSize: "64kb"), use: BlogController.comment)
    app.get("reviews", use: ReviewsController.page)
    // Writing a review, for signed-in customers (JSON, from <bd-review-writer>).
    app.on(.POST, "reviews", "write", body: .collect(maxSize: "64kb"), use: ReviewsController.write)
    // Google Business Profile posts, from the home page's bundle.
    app.get("updates", use: UpdatesController.page)
    app.get("subscriptions", use: PlansController.page)
    app.post("subscriptions", ":id", "checkout", use: PlansController.checkout)
    // For paying customers only. `Paywall()` lets in any plan; name one with
    // `Paywall("pro")` (a plan's key or id). Group any routes you sell access to.
    app.grouped(Paywall()).get("members", use: PlansController.members)
    app.get("todos", use: PageController.todos)

    // Programmatic SEO — one template, N variants, copy owned by the dashboard.
    app.get("services", use: PageController.services)
    app.get("services", ":service", ":area", use: PageController.serviceArea)

    // ── Store ──────────────────────────────────────────────────────────────
    app.get("store", use: StoreController.index)
    app.get("store", "wishlist", use: StoreController.wishlist)
    app.get("store", "compare", use: StoreController.compare)
    app.get("store", "order", use: StoreController.order)
    app.get("store", ":id", use: StoreController.show)
    // Add to cart for the product page's <bd-product-form> and <bd-addon> (JSON).
    app.on(.POST, "api", "bd", "cart", "add", body: .collect(maxSize: "16kb"), use: CartController.addJSON)

    app.get("cart", use: CartController.show)
    app.post("cart", "items", use: CartController.addItem)
    app.post("cart", "clear", use: CartController.clear)
    app.post("cart", "checkout", use: CartController.checkout)

    // ── Customer account ───────────────────────────────────────────────────
    // /my-account shows the sign-in screen when signed out, rendered here
    // (SignInController): password, emailed codes, Google / Apple / GitHub /
    // Discord links — WorkOS underneath, through BD's customer routes.
    app.get("my-account", use: AccountController.page)
    // The dashboard's forms: the plan, and a review of a job or the business.
    app.post("my-account", "plan", use: AccountController.changePlan)
    app.on(.POST, "my-account", "review", body: .collect(maxSize: "64kb"), use: AccountController.review)
    app.post("my-account", "sign-in", use: SignInController.submit)
    app.post("my-account", "sign-in", "check", use: SignInController.check)
    app.on(.GET, "api", "bd-auth", "customer", "**", use: AccountController.customer)
    app.on(.POST, "api", "bd-auth", "customer", "**", body: .collect(maxSize: "64kb"), use: AccountController.customer)
    // Beta sign-up and the business's logos as JSON, for the SDK's
    // createBetaSignup and <bd-logo>. Pages here use BdAccess and #bdLogo.
    app.get("api", "bd-auth", "access", ":program", use: AccessController.show)
    app.on(.POST, "api", "bd-auth", "access", ":program", body: .collect(maxSize: "16kb"), use: AccessController.apply)
    app.get("api", "bd-auth", "branding", use: AccessController.branding)
    app.get("api", "bd-auth", "sign-out", use: AccountController.signOut)
    app.post("api", "bd-auth", "sign-out", use: AccountController.signOut)
    app.get("api", "bd-auth", "delete-account", use: AccountController.deleteAccount)
    app.post("api", "bd-auth", "delete-account", use: AccountController.deleteAccount)

    // ── Forms and quizzes, rendered here by the BdForms engine ─────────────
    // Any form from your dashboard; the home page's contact section is one.
    app.get("forms", ":slug", use: FormRoutes.page)
    app.on(.POST, "forms", ":slug", body: .collect(maxSize: "32mb"), use: FormRoutes.post)
    // A practice quiz or the sample at /quiz (BD_QUIZ), any practice quiz at
    // /quiz/<slug>, an invitation at /quiz-invite/<token> — the link BD's
    // invite emails carry when this site is the quiz's invite domain — and
    // the running clock each quiz page re-reads.
    app.get("quiz", use: QuizRoutes.page)
    app.get("quiz", ":slug", use: QuizRoutes.page)
    app.on(.POST, "quiz", ":slug", body: .collect(maxSize: "1mb"), use: QuizRoutes.post)
    app.get("quiz-invite", ":token", use: QuizRoutes.page)
    app.on(.POST, "quiz-invite", ":token", body: .collect(maxSize: "1mb"), use: QuizRoutes.post)
    app.get("quiz-timer", ":run", use: QuizRoutes.timer)

    // ── Machine endpoints ──────────────────────────────────────────────────
    // Authenticated by HMAC over the raw body, not by session.
    app.post("api", "bd", "revalidate", use: WebhookController.handle)

    // ── SEO / AEO ──────────────────────────────────────────────────────────
    app.get("sitemap.xml", use: SeoController.sitemap)
    app.get("robots.txt", use: SeoController.robots)
    app.get("llms.txt", use: SeoController.llmsTxt)
}
