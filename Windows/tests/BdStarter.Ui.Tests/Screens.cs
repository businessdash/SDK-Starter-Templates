using BdStarter.Tests;
using BusinessDash.SignIn;

namespace BdStarter.Ui.Tests;

/// <summary>Every screen, filled with a business's worth of made-up content: long names, a sale,
/// something sold out, a table in a post.</summary>
internal static class Screens
{
    private const string LongName = "The Extraordinarily Long-Named Waterproof Trail Running Shoe";
    private const string Paragraph =
        "Easy running means you can still talk. Start with three short runs a week, and add ten minutes to one of them each weekend.";

    public static readonly IReadOnlyDictionary<string, Func<Task<AppState>>> All = new Dictionary<string, Func<Task<AppState>>>
    {
        ["store"] = () => Section(Tab.Shop),
        ["store-filters"] = async () =>
        {
            var app = await Section(Tab.Shop);
            ((StoreScreen)app.Current).Filtering = true;
            return app;
        },
        ["store-offline"] = () => Section(Tab.Shop, server: new Server { Offline = true }),
        ["product"] = () => Open(app => new ProductScreen(app, "p1")),
        ["wishlist"] = () => Open(app => new WishlistScreen(app)),
        ["compare"] = () => Open(app => new CompareScreen(app)),
        ["cart"] = () => Section(Tab.Cart),
        ["cart-empty"] = () => Section(Tab.Cart, server: Business().On("GET cart", """{"items":[],"itemCount":0}""")),
        ["order-paying"] = () => Open(app => Order(app, "cs_open")),
        ["order-paid"] = () => Open(app => Order(app, "cs_paid")),
        ["blog"] = () => Section(Tab.Blog),
        ["post"] = () => Open(app => new PostScreen(app, "plan")),
        ["post-signed-in"] = () => Open(app => new PostScreen(app, "plan"), signedIn: true),
        ["post-members"] = () => Open(app => new PostScreen(app, "members")),
        ["reviews"] = () => Open(app => new ReviewsScreen(app)),
        ["review-writing"] = () => Open(app =>
        {
            var screen = new ReviewsScreen(app);
            screen.Writer.OpenCommand.Execute(null);
            return screen;
        }, signedIn: true),
        ["chat"] = () => Section(Tab.Chat),
        ["form"] = () => Section(Tab.Form),
        ["quiz"] = () => Section(Tab.Quiz),
        ["sign-in"] = () => Section(Tab.Account),
        ["account"] = () => Section(Tab.Account, signedIn: true),
        ["account-deleting"] = async () =>
        {
            var app = await Section(Tab.Account, signedIn: true);
            ((AccountScreen)app.Current).AskToDeleteCommand.Execute(null);
            return app;
        },
        ["todos"] = () => Open(app => new TodosScreen(app), signedIn: true),
        ["not-set-up"] = () => Task.FromResult(
            new AppState(new AppSettings(), new MemoryStore(), new FlipBox(), new Server()) { Development = true }),
    };

    /// <summary>A screen, and what to do on it before looking.</summary>
    public static IEnumerable<string> Names =>
        [.. All.Keys, .. Samples.Form.Keys.Select(state => $"form/{state}"), .. Samples.Quiz.Keys.Select(state => $"quiz/{state}")];

    private static OrderScreen Order(AppState app, string id) => new(
        app,
        new BusinessDash.CheckoutSession { StripeUrl = "https://checkout.stripe.com/c/1", SessionId = id },
        new BdLoopback("Done"),
        TimeSpan.FromMilliseconds(20));

    private static async Task<AppState> Section(Tab tab, bool signedIn = false, Server? server = null)
    {
        var app = await App(signedIn, server);
        app.ShowTab(tab);
        return app;
    }

    private static async Task<AppState> Open(Func<AppState, Screen> screen, bool signedIn = false)
    {
        var app = await App(signedIn);
        app.Open(screen(app));
        return app;
    }

    private static async Task<AppState> App(bool signedIn, Server? server = null)
    {
        var settings = Make.Settings with { SiteUrl = "https://example.com", OAuthProviders = BdOAuthProviders.All.ToList() };
        var app = new AppState(settings, new MemoryStore(), new FlipBox(), server ?? Business(), _ => true);
        foreach (var (id, name) in new[] { ("p1", LongName), ("p2", "Socks"), ("p3", "Cap"), ("p4", "Vest") })
        {
            var product = new SavedProduct(id, name, "https://img.example/p.png", 12000);
            app.Wishlist.Toggle(product);
            app.Compare.Toggle(product);
            app.RecentlyViewed.Add(product);
        }

        await app.StartAsync();
        if (signedIn) app.Account.Adopt(Make.Session());
        return app;
    }

    private static string List(int count, Func<int, string> item) => string.Join(',', Enumerable.Range(1, count).Select(item));

    private static string Product(string id, string name) =>
        $$"""
        {"id":"{{id}}","name":"{{name}}","description":"{{Paragraph}}","category":{"name":"Shoes"},
         "productImages":[{"url":"https://img.example/a.png","order":1},{"url":"https://img.example/b.png","order":2}],
         "variants":[{"id":"v1","name":"Blue","price":120,"stock":0},{"id":"v2","name":"Black with reflective trim","price":120}],
         "crossVariantTitles":[{"id":"t1","title":"Size","variantId":null}],
         "crossVariants":[{{List(9, n => $$"""{"id":"o{{n}}","crossVariantTitleId":"t1","value":"{{n + 36}}","price":120,"stock":{{n % 4}} }""")}}],
         "specifications":{"features":["Waterproof to the ankle","Light enough for a long day"],
          "groups":[{"name":"Fit","rows":[{"label":"Drop","value":"8 mm"},{"label":"Recommended surfaces","value":"Trail, gravel and wet grass"}]}]} }
        """;

    private static Server Business()
    {
        var server = new Server()
            .On("GET storefront/products",
                $$"""
                {"items":[{{List(24, n => $$"""{"id":"p{{n}}","name":"{{(n % 5 == 1 ? LongName : $"Product {n}")}}","coverImage":"https://img.example/p.png","cheapestPriceCents":{{n * 1150}},"hasMultipleVariants":{{(n % 2 == 0 ? "true" : "false")}},"isNew":true,"isBestSeller":true,"isOnSale":{{(n % 3 == 0 ? "true" : "false")}},"comparePriceCents":99900,"isLowStock":{{(n % 4 == 0 ? "true" : "false")}},"avgRating":4.5,"reviewCount":128}""")}}],
                 "categoryCounts":[{{List(6, n => $$"""{"categoryId":"c{{n}}","count":{{n}} }""")}}],"priceRange":{"minDollars":9,"maxDollars":1250} }
                """)
            .On("GET storefront/categories", $$"""{"items":[{{List(6, n => $$"""{"id":"c{{n}}","name":"{{(n == 1 ? "Running shoes and accessories" : $"Category {n}")}}"}""")}}]}""")
            .On("GET marketing/bundle", """{"reviews":{"rating":4.5,"totalCount":128,"counts":[{"rating":5,"count":90},{"rating":4,"count":30},{"rating":1,"count":8}]}}""")
            .On("GET cart",
                $$"""
                {"items":[{"id":"l1","productName":"{{LongName}}","variantTitle":"Black with reflective trim · Size 42","productImage":"https://img.example/p.png","unitPrice":1240.5,"quantity":12,"subtotal":14886},
                          {"id":"l2","productName":"Socks","unitPrice":9,"quantity":1,"subtotal":9}],"itemCount":13,"subtotal":14895,"currency":"USD","couponCode":"RUN10"}
                """)
            .On("GET checkout/cs_open", """{"paymentStatus":"unpaid"}""")
            .On("GET checkout/cs_paid", """{"paymentStatus":"paid","customerEmail":"ada.lovelace.of.the.analytical.engine@example.com"}""")
            .On("GET blog/categories", """{"items":[{"id":"k1","name":"Training","description":"Plans that fit a working week."},{"id":"k2","name":"Gear"}]}""")
            .On("GET blog/tags", """{"items":["running","trail","beginners","nutrition","injury-prevention"]}""")
            .On("GET blog/posts",
                $$"""{"items":[{{List(12, n => $$"""{"id":"{{n}}","slug":"plan","title":"{{(n == 1 ? "How to run your first ten kilometres without getting hurt" : $"Post {n}")}}","excerpt":"{{Paragraph}}","imageUrl":"https://img.example/p.png","isPinned":{{(n == 1 ? "true" : "false")}},"publishedAt":"2026-11-18T15:00:00Z"}""")}}],"nextCursor":12}""")
            .On("GET blog/posts/plan",
                $$"""
                {"post":{"id":"1","slug":"plan","title":"How to run your first ten kilometres without getting hurt","authorName":"Priya","publishedAt":"2026-11-18T15:00:00Z","imageUrl":"https://img.example/p.png","tags":["running","beginners"],"ctaLabel":"Book a free running assessment with one of our coaches","ctaHref":"https://example.com",
                 "content":"<h2>Weeks 1 to 3</h2><img src='https://img.example/p.png' alt='A coach on the track' class='bd-img-half bd-img-left'><p>{{Paragraph}} <a href='https://example.com'>Read more</a>.</p><ul><li>Monday<ul><li>20 minutes</li></ul></li><li>Friday</li></ul><blockquote>{{Paragraph}}</blockquote><table><tr><th>Week</th><th>Monday</th><th>Wednesday</th><th>Friday</th><th>Sunday</th></tr><tr><td>1</td><td>20 minutes easy</td><td>Rest or a walk</td><td>20 minutes easy</td><td>30 minutes easy</td></tr></table><pre>pace = time / distance</pre><div class='bd-form-embed bd-form-id--3f0c bd-form--call-me'><a href='https://example.com/f/call-me'>Call me back</a></div><p>{{Paragraph}}</p>"} }
                """)
            .On("GET forms/call-me", """{"id":"f1","slug":"call-me","name":"Call me back","fields":[{"id":"name","type":"text","label":"Your name","required":true},{"id":"phone","type":"phone","label":"Your phone","required":true}]}""")
            .On("GET blog/posts/members", """{"post":{"id":"2","slug":"members","title":"The full twelve week plan","content":"<p>Here's how it starts.</p>"},"access":"paywall"}""")
            .On("GET reviews",
                $$"""{"items":[{{List(12, n => $$"""{"id":"r{{n}}","rating":{{n % 5 + 1}},"text":"{{Paragraph}}","reviewerName":"Reviewer {{n}}","source":"{{(n % 2 == 0 ? "google" : "yelp")}}","reviewUrl":"https://example.com/r","verified":true,"timeCreated":"2026-11-20T10:00:00Z"}""")}}],"nextOffset":12,"totalCount":128}""")
            .On("POST chatbot/persisted-session", """{"sessionId":"s1"}""")
            .On("GET chatbot/messages",
                $$"""{"messages":[{{List(14, n => $$"""{"id":"{{n}}","role":"{{(n % 2 == 0 ? "visitor" : "bot")}}","content":"{{(n % 3 == 0 ? Paragraph : "Hello")}}","createdAt":"t{{n}}"}""")}}]}""")
            .On("GET auth/me", "null")
            .On("GET customer-portal/work",
                """
                {"unlinked":false,"jobs":[
                 {"id":"j1","name":"Gutter replacement and roof edge repair at the back of the house","status":"in_progress","startDate":"2026-09-03","dueDate":"2026-09-10"},
                 {"id":"j2","name":"Roof","status":"done","statusCompletedAt":"2026-08-07T10:00:00.000Z"}]}
                """)
            .On("GET customer-portal/subscription",
                """{"subscription":{"plan":{"name":"Gold home care with quarterly visits"},"hasAccess":true,"cancelledButActive":false,"expiresAt":"2026-12-01T00:00:00Z"},"offerings":[]}""")
            .On("GET data-model/records",
                $$"""{"records":[{{List(40, n => $$"""{"id":"t{{n}}","fields":{"title":"{{(n == 1 ? Paragraph : $"Todo {n}")}}","done":{{(n % 2 == 0 ? "true" : "false")}} } }""")}}],"nextCursor":null}""")
            .On("GET auth/customer/options", """{"name":"Acme Running","password":true,"oauth":["google","apple","github","discord"]}""");
        foreach (var slug in new[] { "plan", "members" })
        {
            server.On($"GET blog/posts/{slug}/like", """{"liked":false,"likesCount":31}""")
                .On($"GET blog/posts/{slug}/comments", $$"""{"items":[{"id":"c1","content":"{{Paragraph}}","authorName":"Theo","createdAt":"2026-11-19T10:00:00Z"}]}""");
        }

        foreach (var (id, name) in new[] { ("p1", LongName), ("p2", "Socks"), ("p3", "Cap"), ("p4", "Vest") })
        {
            server.On($"GET storefront/products/{id}", Product(id, name))
                .On($"GET storefront/products/{id}/reviews", $$"""{"items":[{"id":"r1","rating":5,"title":"Great","body":"{{Paragraph}}","reviewerName":"Priya"}],"avgRating":4.8,"totalCount":12}""")
                .On($"GET storefront/products/{id}/related", $$"""{"items":[{{List(6, n => $$"""{"id":"x{{n}}","name":"{{LongName}}","minPriceDollars":9}""")}}]}""")
                .On($"GET storefront/products/{id}/addons", """{"items":[{"id":"a1","addonProductId":"p2","addonName":"Merino socks for cold mornings","priceCents":900,"variants":[{"variantId":"v9"}]}]}""");
        }

        return server;
    }
}
