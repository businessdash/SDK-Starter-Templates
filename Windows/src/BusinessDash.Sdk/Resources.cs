using System.Text.Json;

namespace BusinessDash;

/// <summary>The calls an app makes most, with models: <c>await client.ProductsAsync()</c>.</summary>
public static class Resources
{
    private static string Segment(string value) => Uri.EscapeDataString(value);

    // ── Storefront ──────────────────────────────────────────────────────────

    public static async Task<IReadOnlyList<Product>> ProductsAsync(
        this BdClient client, int? limit = null, CancellationToken cancel = default) =>
        (await client.GetAsync<ProductListResponse>(
            "storefront/products", new Dictionary<string, string?> { ["limit"] = limit?.ToString() }, cancel: cancel)
            .ConfigureAwait(false)).Items;

    /// <summary>
    /// The full shop grid: the cards, the products per category for the current
    /// search, and the price range in dollars.
    /// </summary>
    /// <param name="minPriceCents"><b>Integer cents.</b></param>
    /// <param name="maxPriceCents"><b>Integer cents.</b></param>
    /// <param name="minRating">1 to 5.</param>
    /// <param name="sort"><c>featured</c>, <c>newest</c>, <c>price-asc</c>, <c>price-desc</c> or <c>rating-desc</c>.</param>
    public static Task<ProductListing> ProductListingAsync(
        this BdClient client,
        string? search = null,
        string? categoryId = null,
        int? minPriceCents = null,
        int? maxPriceCents = null,
        int? minRating = null,
        string? sort = null,
        int limit = 24,
        CancellationToken cancel = default) =>
        client.GetAsync<ProductListing>(
            "storefront/products",
            new Dictionary<string, string?>
            {
                ["meta"] = "1",
                ["search"] = string.IsNullOrWhiteSpace(search) ? null : search,
                ["categoryId"] = categoryId,
                ["minPriceCents"] = minPriceCents?.ToString(),
                ["maxPriceCents"] = maxPriceCents?.ToString(),
                ["minRating"] = minRating?.ToString(),
                ["sort"] = sort,
                ["limit"] = limit.ToString(),
            },
            cancel: cancel);

    /// <summary>The grid's cards alone. See <see cref="ProductListingAsync"/> for the counts and filters.</summary>
    public static async Task<IReadOnlyList<Product>> ProductGridAsync(
        this BdClient client,
        string? search = null,
        string? sort = null,
        int limit = 24,
        CancellationToken cancel = default) =>
        (await client.ProductListingAsync(search: search, sort: sort, limit: limit, cancel: cancel)
            .ConfigureAwait(false)).Items;

    public static async Task<IReadOnlyList<ProductCategory>> CategoriesAsync(
        this BdClient client, CancellationToken cancel = default) =>
        (await client.GetAsync<ProductCategoryList>("storefront/categories", cancel: cancel)
            .ConfigureAwait(false)).Items;

    public static Task<Product> ProductAsync(this BdClient client, string id, CancellationToken cancel = default) =>
        client.GetAsync<Product>($"storefront/products/{Segment(id)}", cancel: cancel);

    /// <summary>A product with its styles, options, photos and specs, for the product page.</summary>
    public static async Task<ProductView> ProductDetailAsync(
        this BdClient client, string id, CancellationToken cancel = default) =>
        ProductView.From(await client.GetAsync<JsonElement>($"storefront/products/{Segment(id)}", cancel: cancel)
            .ConfigureAwait(false));

    public static async Task<IReadOnlyList<RelatedProduct>> RelatedProductsAsync(
        this BdClient client, string id, int limit = 6, CancellationToken cancel = default) =>
        (await client.GetAsync<RelatedProductList>(
            $"storefront/products/{Segment(id)}/related",
            new Dictionary<string, string?> { ["limit"] = limit.ToString() },
            cancel: cancel).ConfigureAwait(false)).Items;

    /// <summary>A product's approved reviews, with its average and how many there are.</summary>
    public static Task<ProductReviewPage> ProductReviewsAsync(
        this BdClient client, string id, int limit = 10, CancellationToken cancel = default) =>
        client.GetAsync<ProductReviewPage>(
            $"storefront/products/{Segment(id)}/reviews",
            new Dictionary<string, string?> { ["limit"] = limit.ToString() },
            cancel: cancel);

    /// <summary>What is sold alongside a product. Each goes in the cart as its own line.</summary>
    public static async Task<IReadOnlyList<ProductAddon>> ProductAddonsAsync(
        this BdClient client, string id, CancellationToken cancel = default) =>
        (await client.GetAsync<ProductAddonList>($"storefront/products/{Segment(id)}/addons", cancel: cancel)
            .ConfigureAwait(false)).Items;

    // ── Cart + checkout ─────────────────────────────────────────────────────

    private static Dictionary<string, string> Visitor(string token) => new() { ["X-BD-Cart-Visitor"] = token };

    public static Task<CartSnapshot> CartAsync(
        this BdClient client, string visitorToken, CancellationToken cancel = default) =>
        client.GetAsync<CartSnapshot>("cart", headers: Visitor(visitorToken), cancel: cancel);

    /// <summary>
    /// Add a product in a style with its chosen options (<c>{"Size": "M"}</c>,
    /// from <see cref="ProductView.ChosenOptions"/>).
    /// </summary>
    public static Task<CartSnapshot> CartAddAsync(
        this BdClient client,
        string visitorToken,
        string productId,
        int quantity = 1,
        string? variantId = null,
        IReadOnlyDictionary<string, string>? options = null,
        CancellationToken cancel = default) =>
        client.PostAsync<CartSnapshot>(
            "cart/items",
            new CartAddItemInput(productId, quantity, variantId, options is { Count: > 0 } ? options : null),
            Visitor(visitorToken),
            cancel);

    public static Task<CartSnapshot> CartSetQuantityAsync(
        this BdClient client, string visitorToken, string itemId, int quantity, CancellationToken cancel = default) =>
        client.PatchAsync<CartSnapshot>(
            $"cart/items/{Segment(itemId)}", new CartQuantityInput(quantity), Visitor(visitorToken), cancel);

    public static Task<CartSnapshot> CartRemoveAsync(
        this BdClient client, string visitorToken, string itemId, CancellationToken cancel = default) =>
        client.DeleteAsync<CartSnapshot>($"cart/items/{Segment(itemId)}", Visitor(visitorToken), cancel);

    public static Task<CartSnapshot> CartClearAsync(
        this BdClient client, string visitorToken, CancellationToken cancel = default) =>
        client.PostAsync<CartSnapshot>("cart/clear", null, Visitor(visitorToken), cancel);

    /// <summary>A code the business doesn't know answers 4xx with a message to show.</summary>
    public static Task<CartSnapshot> CartApplyCouponAsync(
        this BdClient client, string visitorToken, string code, CancellationToken cancel = default) =>
        client.PostAsync<CartSnapshot>("cart/coupon", new CouponInput(code), Visitor(visitorToken), cancel);

    public static Task<CartSnapshot> CartRemoveCouponAsync(
        this BdClient client, string visitorToken, CancellationToken cancel = default) =>
        client.DeleteAsync<CartSnapshot>("cart/coupon", Visitor(visitorToken), cancel);

    /// <summary>
    /// Hand off to Stripe. Open <see cref="CheckoutSession.StripeUrl"/> in the
    /// browser: no card details pass through the app.
    /// </summary>
    public static Task<CheckoutSession> StartCheckoutAsync(
        this BdClient client,
        string visitorToken,
        string successUrl,
        string cancelUrl,
        CancellationToken cancel = default) =>
        client.PostAsync<CheckoutSession>(
            "checkout/start", new CheckoutUrls(successUrl, cancelUrl), Visitor(visitorToken), cancel);

    /// <summary>Was it paid? <paramref name="sessionId"/> is Stripe's <c>session_id</c>.</summary>
    public static Task<CheckoutStatus> CheckoutStatusAsync(
        this BdClient client, string sessionId, CancellationToken cancel = default) =>
        client.GetAsync<CheckoutStatus>($"checkout/{Segment(sessionId)}", cancel: cancel);

    // ── Blog ────────────────────────────────────────────────────────────────
    //
    // Liking and commenting are done as the signed-in customer: their session
    // token goes out as X-BD-Session-Token (the portal's header, not the
    // x-bd-session that sign-in's auth/me takes).

    private static Dictionary<string, string>? Session(string? token) =>
        token is null ? null : new() { ["X-BD-Session-Token"] = token };

    public static async Task<IReadOnlyList<BlogPost>> PostsAsync(
        this BdClient client, int limit = 20, CancellationToken cancel = default) =>
        (await client.BlogPageAsync(limit, cancel: cancel).ConfigureAwait(false)).Items;

    /// <summary>A page of posts, newest first. Pass the last page's <c>NextCursor</c> for more.</summary>
    public static Task<BlogPage> BlogPageAsync(
        this BdClient client,
        int limit = 20,
        int? cursor = null,
        string? categoryId = null,
        CancellationToken cancel = default) =>
        client.GetAsync<BlogPage>(
            "blog/posts",
            new Dictionary<string, string?>
            {
                ["limit"] = limit.ToString(),
                ["cursor"] = cursor?.ToString(),
                ["categoryId"] = categoryId,
            },
            cancel: cancel);

    public static async Task<IReadOnlyList<BlogCategory>> BlogCategoriesAsync(
        this BdClient client, CancellationToken cancel = default) =>
        (await client.GetAsync<BlogCategoryList>("blog/categories", cancel: cancel).ConfigureAwait(false)).Items;

    public static async Task<IReadOnlyList<string>> BlogTagsAsync(
        this BdClient client, CancellationToken cancel = default) =>
        (await client.GetAsync<BlogTagList>("blog/tags", cancel: cancel).ConfigureAwait(false)).Items;

    /// <summary>Signed in, a members-only post comes back whole when the customer may read it.</summary>
    public static Task<BlogPostDetail> BlogPostAsync(
        this BdClient client, string slug, string? sessionToken = null, CancellationToken cancel = default) =>
        client.GetAsync<BlogPostDetail>($"blog/posts/{Segment(slug)}", headers: Session(sessionToken), cancel: cancel);

    public static Task<PostLikes> PostLikesAsync(
        this BdClient client, string slug, string? sessionToken = null, CancellationToken cancel = default) =>
        client.GetAsync<PostLikes>($"blog/posts/{Segment(slug)}/like", headers: Session(sessionToken), cancel: cancel);

    /// <summary>Like, or unlike when already liked.</summary>
    public static Task<PostLikes> TogglePostLikeAsync(
        this BdClient client, string slug, string sessionToken, CancellationToken cancel = default) =>
        client.PostAsync<PostLikes>($"blog/posts/{Segment(slug)}/like", null, Session(sessionToken), cancel);

    /// <summary>Approved comments, oldest first.</summary>
    public static async Task<IReadOnlyList<BlogComment>> PostCommentsAsync(
        this BdClient client, string slug, int limit = 50, CancellationToken cancel = default) =>
        (await client.GetAsync<BlogCommentList>(
            $"blog/posts/{Segment(slug)}/comments",
            new Dictionary<string, string?> { ["limit"] = limit.ToString() },
            cancel: cancel).ConfigureAwait(false)).Items;

    public static Task<CommentPosted> PostCommentAsync(
        this BdClient client, string slug, string content, string sessionToken, CancellationToken cancel = default) =>
        client.PostAsync<CommentPosted>(
            $"blog/posts/{Segment(slug)}/comments", new CommentInput(content), Session(sessionToken), cancel);

    // ── Reviews of the business, and the page bundle ────────────────────────

    public static async Task<IReadOnlyList<Review>> ReviewsAsync(
        this BdClient client, int limit = 10, int offset = 0, CancellationToken cancel = default) =>
        (await client.ReviewPageAsync(limit, offset, cancel: cancel).ConfigureAwait(false)).Items;

    /// <summary>A page of reviews, newest first; <paramref name="source"/> keeps one platform's.</summary>
    public static Task<ReviewPage> ReviewPageAsync(
        this BdClient client,
        int limit = Reviews.PageSize,
        int offset = 0,
        string? source = null,
        CancellationToken cancel = default) =>
        client.GetAsync<ReviewPage>(
            "reviews",
            new Dictionary<string, string?>
            {
                ["limit"] = limit.ToString(),
                ["offset"] = offset.ToString(),
                ["source"] = source,
            },
            cancel: cancel);

    /// <summary>The marketing bundle for one page of the site: whatever <c>bd.config.ts</c> declared.</summary>
    public static Task<JsonElement> PageBundleAsync(
        this BdClient client, string pageKey = "home", CancellationToken cancel = default) =>
        client.GetAsync<JsonElement>(
            client.SitePath("marketing/bundle"),
            new Dictionary<string, string?> { ["pageKey"] = pageKey },
            cancel: cancel);

    /// <summary>The average and a count per star, from the page bundle. Null when the site has none.</summary>
    public static async Task<ReviewTotals?> ReviewTotalsAsync(this BdClient client, CancellationToken cancel = default)
    {
        var bundle = await client.PageBundleAsync(cancel: cancel).ConfigureAwait(false);
        return bundle.At("reviews") is { ValueKind: JsonValueKind.Object } reviews
            ? BdClient.Read<ReviewTotals>(reviews, client.SitePath("marketing/bundle"))
            : null;
    }

    // ── Plans + forms ───────────────────────────────────────────────────────

    public static async Task<IReadOnlyList<SubscriptionPlan>> SubscriptionPlansAsync(
        this BdClient client, CancellationToken cancel = default) =>
        (await client.GetAsync<SubscriptionListResponse>("subscriptions", cancel: cancel)
            .ConfigureAwait(false)).Items;

    /// <summary>
    /// Send a form without drawing it, which is also how an app adds a row to the
    /// custom database: point the form's output at the table and post here.
    /// There is no direct insert, so the platform always does the checking.
    /// </summary>
    /// <param name="sessionToken">The signed-in customer, so a row the form adds
    /// to a table with an owner policy (row-level security) becomes theirs.</param>
    /// <param name="idempotencyKey">One per submission, such as a new GUID. Sending
    /// it again returns the first submission instead of storing another.</param>
    public static Task<FormSubmitResult> SubmitFormAsync(
        this BdClient client,
        string slug,
        IReadOnlyDictionary<string, string> data,
        string? submitterEmail = null,
        string? sessionToken = null,
        string? idempotencyKey = null,
        CancellationToken cancel = default)
    {
        var headers = Session(sessionToken) ?? [];
        if (idempotencyKey is not null) headers["Idempotency-Key"] = idempotencyKey;
        return client.PostAsync<FormSubmitResult>(
            $"forms/{Segment(slug)}", new FormSubmitInput(data, submitterEmail), headers, cancel);
    }
}
