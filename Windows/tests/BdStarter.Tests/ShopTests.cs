namespace BdStarter.Tests;

public class ShopTests
{
    private const string Listing =
        """
        {"items":[{"id":"p1","name":"Trainer","cheapestPriceCents":12000,"hasMultipleVariants":true,"isNew":true,"avgRating":4.5,"reviewCount":2},
                  {"id":"p2","name":"Socks","cheapestPriceCents":900,"isOnSale":true,"comparePriceCents":1200,"isLowStock":true}],
         "categoryCounts":[{"categoryId":"c1","count":2}],"priceRange":{"minDollars":9,"maxDollars":120}}
        """;

    private static Server Shop() => new Server()
        .On("GET storefront/products", Listing)
        .On("GET storefront/categories", """{"items":[{"id":"c1","name":"Shoes"},{"id":"c2","name":"Hats"}]}""")
        .On("GET marketing/bundle", """{"reviews":{"rating":4.1,"totalCount":14,"counts":[]}}""");

    [Fact]
    public async Task TheGridCategoriesAndRatingLoad()
    {
        var store = new StoreScreen(Make.App(Shop()));
        Assert.True(store.FirstLoad);
        await store.ShowAsync();
        Assert.Equal(["From $120.00", "$9.00"], store.Products.Select(card => card.Price));
        Assert.Equal(("New", "Sale", "$12.00"), (store.Products[0].Badges, store.Products[1].Badges, store.Products[1].OldPrice));
        // A category with nothing in it isn't offered.
        Assert.Equal(["All", "Shoes 2"], store.Categories!.Items.Select(item => item.Label));
        Assert.Equal("4.1 · 14 reviews", store.RatingLabel);
        Assert.Equal("2 products", store.CountLabel);
        Assert.Equal("Lowest price (from $9)", store.MinLabel);
    }

    [Fact]
    public async Task FiltersApplyTogetherInCentsAndSwapWhenBackwards()
    {
        var server = Shop();
        var store = new StoreScreen(Make.App(server));
        await store.ShowAsync();
        store.MinText = "$80";
        store.MaxText = "12.50";
        store.RatingChoices.Items[0].Selected = true;
        store.SortChoices.Items.Single(item => item.Id == "price-asc").Selected = true;
        Assert.Single(server.To("GET storefront/products"));
        await store.ApplyFiltersAsync();
        var query = server.To("GET storefront/products")[1].Query;
        Assert.Contains("minPriceCents=1250", query);
        Assert.Contains("maxPriceCents=8000", query);
        Assert.Contains("minRating=4", query);
        Assert.Contains("sort=price-asc", query);
        Assert.Equal(("12.50", "80"), (store.MinText, store.MaxText));
        Assert.Equal("Filters (2) · Price: low to high", store.FiltersLabel);
    }

    [Fact]
    public async Task TypingSearchesOnceItStopsAndClearStartsOver()
    {
        var server = Shop();
        var store = new StoreScreen(Make.App(server), TimeSpan.FromMilliseconds(30));
        await store.ShowAsync();
        server.On("GET storefront/products", """{"items":[]}""");
        foreach (var text in new[] { "t", "tr", "tra" }) store.Search = text;
        await Make.Until(() => store.Empty is not null);
        Assert.Contains("search=tra", Assert.Single(server.To("GET storefront/products").Skip(1)).Query);
        Assert.Equal(("No matches", true), (store.Empty, store.CanClear));
        await store.ClearAllAsync();
        Assert.Equal(("", "No products yet", false), (store.Search, store.Empty, store.CanClear));
    }

    [Fact]
    public async Task PickingACategoryKeepsTheRowAndASecondClickClearsIt()
    {
        var server = Shop();
        var store = new StoreScreen(Make.App(server));
        await store.ShowAsync();
        var row = store.Categories!;
        row.Items[1].Selected = true;
        await Make.Until(() => server.To("GET storefront/products").Count == 2 && !store.Loading);
        Assert.Contains("c1", server.To("GET storefront/products")[1].Query);
        Assert.Same(row, store.Categories);
        Assert.True(row.Items[1].Selected);
        row.Items[1].Selected = false;
        Assert.True(row.Items[0].Selected);
    }

    [Fact]
    public async Task AFailedFirstLoadOffersRetryAndALaterOneKeepsTheGrid()
    {
        var server = new Server { Offline = true };
        var store = new StoreScreen(Make.App(server));
        await store.ShowAsync();
        Assert.Equal(("Couldn't load the store.", true), (store.Notice, store.CanRetry));
        server.Offline = false;
        server.On("GET storefront/products", Listing);
        await store.LoadAsync();
        Assert.Null(store.Notice);
        server.Offline = true;
        await store.LoadAsync();
        Assert.Equal((2, "Couldn't update. Try again."), (store.Products.Count, store.UpdateProblem));
    }

    private const string Trainer =
        """
        {"id":"p1","name":"Trainer","productImages":[{"url":"a.jpg","order":1},{"url":"b.jpg","order":2}],
         "variants":[{"id":"v1","name":"Blue","price":120,"stock":0},{"id":"v2","name":"Black","price":120}],
         "crossVariantTitles":[{"id":"t1","title":"Size","variantId":null}],
         "crossVariants":[{"id":"o1","crossVariantTitleId":"t1","value":"S","price":120},
                          {"id":"o2","crossVariantTitleId":"t1","value":"L","price":125,"stock":3}],
         "specifications":{"groups":[{"name":"Fit","rows":[{"label":"Drop","value":"8 mm"}]}]}}
        """;

    private static Server Product() => new Server()
        .On("GET storefront/products/p1", Trainer)
        .On("GET storefront/products/p1/reviews", """{"items":[{"id":"r1","rating":5,"body":"Great"}],"avgRating":5,"totalCount":12}""")
        .On("GET storefront/products/p1/related", """{"items":[{"id":"p2","name":"Socks","minPriceDollars":9}]}""")
        .On("GET storefront/products/p1/addons", """{"items":[{"id":"a1","addonProductId":"p2","addonName":"Socks","priceCents":900,"variants":[{"variantId":"v9"}]}]}""");

    [Fact]
    public async Task AProductNeedsItsOptionsBeforeItGoesInTheCart()
    {
        var server = Product().On("POST cart/items", """{"items":[{"id":"l1","quantity":2}],"itemCount":2}""");
        var app = Make.App(server);
        var product = new ProductScreen(app, "p1");
        await product.ShowAsync();
        // Opens on the style that can be bought.
        Assert.Equal("v2", product.VariantId);
        Assert.Equal("Blue, sold out", product.Styles!.Items[0].Spoken);
        Assert.Equal(("From $120.00", "Choose options", false), (product.PriceLabel, product.AddLabel, product.CanAdd));
        await product.AddToCartAsync();
        Assert.Empty(server.To("POST cart/items"));

        product.Options[0].Items.Single(item => item.Label == "L").Selected = true;
        Assert.Equal(("$125.00", "Only 3 left", "Size: L"), (product.PriceLabel, product.StockNote, product.Options[0].Heading));
        product.Quantity = 9;
        Assert.Equal((3, false), (product.Quantity, product.CanHaveMore));
        product.Quantity = 2;
        await product.AddToCartAsync();
        var sent = Assert.Single(server.To("POST cart/items"));
        Assert.Equal("""{"productId":"p1","quantity":2,"variantId":"v2","options":{"Size":"L"}}""", sent.Body);
        Assert.Equal(app.VisitorToken, sent.Header("X-BD-Cart-Visitor"));
        Assert.Equal(("Added Trainer to your cart.", 2), (product.AddedNote, app.CartCount));

        product.Styles.Items[0].Selected = true;
        Assert.Equal(("Unavailable", null, false), (product.PriceLabel, product.AddedNote, product.CanAdd));
    }

    [Fact]
    public async Task TheRestOfTheProductPageLoads()
    {
        var server = Product().On("POST cart/items", """{"items":[],"itemCount":1}""");
        var app = Make.App(server, settings: Make.Settings with { SiteUrl = "https://example.com/" });
        app.RecentlyViewed.Add(new SavedProduct("p0", "Older", null, 100));
        var product = new ProductScreen(app, "p1");
        await product.ShowAsync();
        Assert.Equal("https://example.com/store/p1", product.Link);
        Assert.Equal("$9.00", Assert.Single(product.Related!.Items).Price);
        Assert.Equal(["p0"], product.Recent!.Items.Select(item => item.Id));
        Assert.Equal(["p1", "p0"], app.RecentlyViewed.Items.Select(item => item.Id));
        Assert.Equal(("5.0 · 12", true), (product.ReviewsLabel, product.HasMoreReviews));
        Assert.Equal("Trainer, photo 1 of 2", product.PhotoSpoken);
        product.PreviousPhotoCommand.Execute(null);
        Assert.Equal("b.jpg", product.Photo);
        product.Addons[0].Add.Execute(null);
        await Make.Until(() => product.Addons[0].Added);
        Assert.Contains("\"variantId\":\"v9\"", server.To("POST cart/items")[0].Body);
        product.MoreReviewsCommand.Execute(null);
        await Make.Until(() => server.To("GET storefront/products/p1/reviews").Count == 2);
        Assert.Contains("limit=20", server.To("GET storefront/products/p1/reviews")[1].Query);
    }

    [Fact]
    public async Task ARefusalShowsBusinessDashsWordsAndAMissingProductSaysSo()
    {
        var app = Make.App(Product().On("POST cart/items", """{"message":"Only 1 left in that size."}""", 409));
        var product = new ProductScreen(app, "p1");
        await product.ShowAsync();
        product.Options[0].Items[0].Selected = true;
        await product.AddToCartAsync();
        Assert.Equal("Only 1 left in that size.", product.Problem);
        var gone = new ProductScreen(app, "nope");
        await gone.ShowAsync();
        Assert.Equal("Product not found.", gone.Notice);
    }

    [Fact]
    public async Task CompareLinesUpWhatTheProductsHave()
    {
        var app = Make.App(Product().On("GET storefront/products/p2", """{"id":"p2","name":"Socks","variants":[{"id":"v","name":"One size","price":9}]}"""));
        foreach (var id in new[] { "p1", "gone", "p2" }) app.Compare.Toggle(new SavedProduct(id, id, null, null));
        var compare = new CompareScreen(app);
        await compare.ShowAsync();
        Assert.Equal(["Trainer", "Socks"], compare.Columns.Select(column => column.Name));
        var rows = compare.Rows.ToDictionary(row => row.Label, row => row.Values);
        Assert.Equal(["$120.00", "$9.00"], rows["Price"]);
        Assert.Equal(["5.0 stars (12)", "No reviews"], rows["Rating"]);
        Assert.Equal(["8 mm", "None"], rows["Drop"]);
        compare.RemoveCommand.Execute("p1");
        Assert.Equal((1, false), (compare.Columns.Count, app.Compare.Contains("p1")));
        compare.ClearCommand.Execute(null);
        Assert.StartsWith("Nothing to compare", compare.Notice);
    }
}

public class CartTests
{
    private const string Full =
        """{"items":[{"id":"l1","productName":"Trainer","unitPrice":120,"quantity":1,"subtotal":120}],"itemCount":1,"subtotal":120,"currency":"USD"}""";

    private static async Task<CartScreen> Open(AppState app)
    {
        app.ShowTab(Tab.Cart);
        var cart = Assert.IsType<CartScreen>(app.Current);
        await Make.Until(() => !cart.Loading);
        return cart;
    }

    [Fact]
    public async Task QuantityZeroRemovesTheLine()
    {
        var server = new Server().On("GET cart", Full)
            .On("PATCH cart/items/l1", Full.Replace("\"quantity\":1", "\"quantity\":2").Replace("\"itemCount\":1", "\"itemCount\":2"))
            .On("DELETE cart/items/l1", """{"items":[],"itemCount":0}""");
        var app = Make.App(server);
        var cart = await Open(app);
        Assert.Equal(("Trainer", "$120.00", "Remove Trainer"), (cart.Lines[0].Name, cart.Subtotal, cart.Lines[0].FewerSpoken));
        cart.Lines[0].More.Execute(null);
        await Make.Until(() => app.CartCount == 2 && cart.Idle);
        Assert.Equal("Cart, 2 items", app.Sections[1].Spoken);
        cart.Lines[0].Remove.Execute(null);
        await Make.Until(() => cart.IsEmpty && cart.Idle);
        Assert.Equal((0, false), (app.CartCount, app.Sections[1].HasBadge));
    }

    [Fact]
    public async Task ACouponIsAppliedRefusedAndRemoved()
    {
        var server = new Server().On("GET cart", Full).On("DELETE cart/coupon", Full)
            .On("POST cart/coupon", sent => sent.Body.Contains("RUN10")
                ? (200, Full[..^1] + ",\"couponCode\":\"RUN10\"}")
                : (400, """{"message":"That coupon has expired."}"""));
        var cart = await Open(Make.App(server));
        cart.Code = " OLD ";
        await cart.ApplyCouponAsync();
        Assert.Equal(("That coupon has expired.", " OLD "), (cart.Note, cart.Code));
        cart.Code = "RUN10";
        await cart.ApplyCouponAsync();
        Assert.Equal(("Coupon RUN10 applied", "", null), (cart.Coupon, cart.Code, cart.Note));
        cart.RemoveCouponCommand.Execute(null);
        await Make.Until(() => cart.NoCoupon && cart.Idle);
    }

    [Fact]
    public async Task PayingInTheBrowserThanksTheCustomer()
    {
        var paid = false;
        var server = new Server()
            .On("GET cart", _ => (200, paid ? """{"items":[],"itemCount":0}""" : Full))
            .On("POST checkout/start", """{"stripeUrl":"https://checkout.stripe.com/c/1","sessionId":"cs_1"}""")
            .On("GET checkout/cs_1", _ => (200, paid ? """{"paymentStatus":"paid","customerEmail":"ada@example.com"}""" : """{"paymentStatus":"unpaid"}"""));
        var opened = new List<string>();
        var app = Make.App(server, opened: opened);
        var cart = await Open(app);
        await cart.CheckoutAsync();
        Assert.Equal(["https://checkout.stripe.com/c/1"], opened);
        var order = Assert.IsType<OrderScreen>(app.Current);
        Assert.True(order.Paying);
        var urls = Make.Json(server.To("POST checkout/start")[0].Body);
        var success = urls.GetProperty("successUrl").GetString()!;
        Assert.StartsWith("http://127.0.0.1:", success);
        paid = true;
        using var browser = new HttpClient();
        Assert.Contains("go back to the app", await browser.GetStringAsync(success + "?session_id=cs_1"));
        await Make.Until(() => order.Done && app.CartCount == 0);
        Assert.Equal("Thank you for your order", order.Heading);
        Assert.Equal("Your payment went through. A receipt is on its way to ada@example.com.", order.Detail);
        app.Back();
        Assert.IsType<CartScreen>(app.Current);
    }

    [Fact]
    public async Task PaidIsNoticedWithoutTheBrowserComingBack()
    {
        var server = new Server().On("GET cart", """{"items":[]}""").On("GET checkout/cs_1", """{"paymentStatus":"paid"}""");
        var app = Make.App(server);
        var order = new OrderScreen(
            app,
            new BusinessDash.CheckoutSession { StripeUrl = "https://checkout.stripe.com/c/1", SessionId = "cs_1" },
            new BusinessDash.SignIn.BdLoopback("Done"),
            TimeSpan.FromMilliseconds(20));
        await order.ShowAsync();
        Assert.Equal("Your payment went through.", order.Detail);
        order.Close();
    }

    [Fact]
    public async Task CancellingInTheBrowserGoesBackToTheCart()
    {
        var server = new Server().On("GET cart", Full)
            .On("POST checkout/start", """{"stripeUrl":"https://checkout.stripe.com/c/1","sessionId":"cs_1"}""");
        var app = Make.App(server);
        var cart = await Open(app);
        await cart.CheckoutAsync();
        var cancel = Make.Json(server.To("POST checkout/start")[0].Body).GetProperty("cancelUrl").GetString()!;
        using var browser = new HttpClient();
        await browser.GetStringAsync(cancel);
        await Make.Until(() => app.Current is CartScreen);
        Assert.Equal((0, 1), (app.Stack.Count, cart.Lines.Count));
    }

    [Fact]
    public async Task ACheckoutThatCantStartStaysOnTheCart()
    {
        var server = new Server().On("GET cart", Full).On("POST checkout/start", """{"message":"Add your items again."}""", 400);
        var opened = new List<string>();
        var app = Make.App(server, opened: opened);
        var cart = await Open(app);
        await cart.CheckoutAsync();
        Assert.Equal(("Add your items again.", true, 0), (cart.Note, cart.Idle, opened.Count));
        Assert.Same(cart, app.Current);
    }
}
