using System.Text.Json;
using System.Text.Json.Serialization;

namespace BusinessDash;

// Nearly every field has a default. The platform's answers grow from release to
// release, and an app that refuses to read one because of a missing or new field
// breaks on somebody else's deploy.

// ── Storefront ──────────────────────────────────────────────────────────────

/// <summary>
/// A product card, as the storefront grid returns it. The names are the
/// platform's: the price is <see cref="CheapestPriceCents"/> (a product can have
/// styles, so there is no single price) and the photo is <see cref="CoverImage"/>.
/// A card has no currency; the cart does.
/// </summary>
public sealed record Product
{
    public required string Id { get; init; }
    public string Name { get; init; } = "";
    public string? Description { get; init; }
    public string? CategoryId { get; init; }

    /// <summary><b>Integer cents.</b> The cheapest style's price. See <see cref="Money"/>.</summary>
    public int? CheapestPriceCents { get; init; }

    /// <summary><b>Integer cents.</b></summary>
    public int? ComparePriceCents { get; init; }
    public string? CoverImage { get; init; }
    public double? AvgRating { get; init; }
    public int? ReviewCount { get; init; }
    public bool? IsOnSale { get; init; }
    public bool? IsNew { get; init; }
    public bool? IsBestSeller { get; init; }
    public bool? IsLowStock { get; init; }

    /// <summary>More than one style: the card's price reads "from".</summary>
    public bool? HasMultipleVariants { get; init; }
}

/// <summary>Every list answer is keyed <c>items</c>, not the plural of the thing.</summary>
public sealed record ProductListResponse
{
    public IReadOnlyList<Product> Items { get; init; } = [];
}

/// <summary>
/// The full shop grid (<c>meta=1</c>): the cards, how many products each category
/// holds for the current search, and the price range in <b>dollars</b>.
/// </summary>
public sealed record ProductListing
{
    public IReadOnlyList<Product> Items { get; init; } = [];

    [JsonPropertyName("categoryCounts")]
    public IReadOnlyList<CategoryCount> CategoryCountRows { get; init; } = [];
    public PriceRange? PriceRange { get; init; }

    /// <summary>Products per category id.</summary>
    [JsonIgnore]
    public IReadOnlyDictionary<string, int> CategoryCounts
    {
        get
        {
            var counts = new Dictionary<string, int>();
            foreach (var row in CategoryCountRows)
            {
                if (row.CategoryId is { } id) counts[id] = row.Count;
            }

            return counts;
        }
    }
}

/// <summary>A count names its category by id only.</summary>
public sealed record CategoryCount
{
    public string? CategoryId { get; init; }
    public int Count { get; init; }
}

/// <summary><b>Dollars</b>, unlike a card's cents.</summary>
public sealed record PriceRange
{
    public double? MinDollars { get; init; }
    public double? MaxDollars { get; init; }
}

public sealed record ProductCategory
{
    public required string Id { get; init; }
    public string Name { get; init; } = "";
    public string? Slug { get; init; }
}

public sealed record ProductCategoryList
{
    public IReadOnlyList<ProductCategory> Items { get; init; } = [];
}

/// <summary>A "you might also like" card. Its price is in <b>dollars</b>.</summary>
public sealed record RelatedProduct
{
    public required string Id { get; init; }
    public string Name { get; init; } = "";
    public string? CoverImageUrl { get; init; }

    /// <summary><b>Dollars.</b></summary>
    public double? MinPriceDollars { get; init; }
}

public sealed record RelatedProductList
{
    public IReadOnlyList<RelatedProduct> Items { get; init; } = [];
}

/// <summary>A review of one product, written in the shop. Not a <see cref="Review"/> of the business.</summary>
public sealed record ProductReview
{
    public required string Id { get; init; }
    public int Rating { get; init; }
    public string? Title { get; init; }

    [JsonPropertyName("body")]
    public string? BodyText { get; init; }

    /// <summary>What older rows call the body.</summary>
    public string? Content { get; init; }
    public string? ReviewerName { get; init; }
    public string? CreatedAt { get; init; }

    [JsonIgnore]
    public string? Body => BodyText ?? Content;
}

public sealed record ProductReviewPage
{
    public IReadOnlyList<ProductReview> Items { get; init; } = [];
    public double? AvgRating { get; init; }
    public int TotalCount { get; init; }
    public int? NextCursor { get; init; }
}

/// <summary>
/// Something sold alongside a product ("Add socks"). It goes in the cart as its
/// own product, in its first style.
/// </summary>
public sealed record ProductAddon
{
    public required string Id { get; init; }
    public required string AddonProductId { get; init; }

    [JsonPropertyName("addonName")]
    public string Name { get; init; } = "";
    public string? GroupLabel { get; init; }

    /// <summary><b>Integer cents.</b></summary>
    public int? PriceCents { get; init; }

    /// <summary><b>Integer cents.</b></summary>
    public int? OriginalPriceCents { get; init; }
    public string? ImageUrl { get; init; }
    public IReadOnlyList<JsonElement> Variants { get; init; } = [];

    /// <summary>The style it goes in as (<c>variantId</c>, or <c>id</c> as the web starters also read).</summary>
    [JsonIgnore]
    public string? FirstVariantId =>
        Variants.Count == 0 ? null : Variants[0].Text("variantId") ?? Variants[0].Text("id");
}

public sealed record ProductAddonList
{
    public IReadOnlyList<ProductAddon> Items { get; init; } = [];
}

// ── Cart + checkout ─────────────────────────────────────────────────────────

public sealed record CartItem
{
    public required string Id { get; init; }
    public int Quantity { get; init; } = 1;
    public string? ProductId { get; init; }
    public string? VariantId { get; init; }
    public string? ProductName { get; init; }

    /// <summary>The style and options, such as "Onyx · Size 42".</summary>
    public string? VariantTitle { get; init; }
    public string? ProductImage { get; init; }

    /// <summary><b>Already decimal</b>, unlike <see cref="Product.CheapestPriceCents"/>.</summary>
    public double? UnitPrice { get; init; }

    /// <summary><b>Already decimal.</b></summary>
    public double? Subtotal { get; init; }

    [JsonPropertyName("name")]
    public string? PlainName { get; init; }

    /// <summary>The API says <c>productName</c>; <c>name</c> is read too, as the web starters do.</summary>
    [JsonIgnore]
    public string? Name => ProductName ?? PlainName;
}

public sealed record CartSnapshot
{
    public static CartSnapshot Empty { get; } = new();

    public IReadOnlyList<CartItem> Items { get; init; } = [];

    /// <summary><b>Already decimal.</b></summary>
    public double? Subtotal { get; init; }
    public string? Currency { get; init; }
    public string? CouponCode { get; init; }
    public int? ItemCount { get; init; }

    [JsonIgnore]
    public bool IsEmpty => Items.Count == 0;

    /// <summary>Units in the cart, for a badge.</summary>
    [JsonIgnore]
    public int Units => ItemCount ?? Items.Sum(item => item.Quantity);
}

/// <param name="Options">The chosen options by group title: <c>{"Size": "M"}</c>.</param>
public sealed record CartAddItemInput(
    string ProductId,
    int Quantity,
    string? VariantId = null,
    IReadOnlyDictionary<string, string>? Options = null);

public sealed record CartQuantityInput(int Quantity);

public sealed record CouponInput(string Code);

public sealed record CheckoutUrls(string SuccessUrl, string CancelUrl);

public sealed record CheckoutSession
{
    /// <summary>The name is <c>stripeUrl</c>, not <c>url</c>.</summary>
    public required string StripeUrl { get; init; }
    public string? SessionId { get; init; }
    public int? TotalAmountCents { get; init; }
}

/// <summary>Where a Stripe checkout stands, read after the customer comes back.</summary>
public sealed record CheckoutStatus
{
    public string? PaymentStatus { get; init; }
    public string? CustomerEmail { get; init; }

    [JsonIgnore]
    public bool IsPaid => PaymentStatus == "paid";
}

// ── Blog ────────────────────────────────────────────────────────────────────

public sealed record BlogPost
{
    public required string Id { get; init; }
    public string Slug { get; init; } = "";
    public string Title { get; init; } = "";
    public string? Excerpt { get; init; }

    /// <summary>HTML from the dashboard's editor. Read it with <see cref="PostBlocks.From"/>.</summary>
    public string? Content { get; init; }
    public string? ImageUrl { get; init; }

    /// <summary><c>public</c>, <c>followers</c> or <c>paid</c>.</summary>
    public string? AccessLevel { get; init; }
    public string? CategoryId { get; init; }
    public string? PublishedAt { get; init; }
    public bool IsPinned { get; init; }
    public string? AuthorName { get; init; }
    public string? AuthorAvatarUrl { get; init; }
    public IReadOnlyList<string> Tags { get; init; } = [];
    public int Likes { get; init; }

    /// <summary>A call to action under the post: a label, an address and a line about it.</summary>
    public string? CtaLabel { get; init; }
    public string? CtaHref { get; init; }
    public string? CtaDescription { get; init; }
}

/// <summary>A page of posts, newest first; pass <see cref="NextCursor"/> back for the next page.</summary>
public sealed record BlogPage
{
    public IReadOnlyList<BlogPost> Items { get; init; } = [];
    public int? NextCursor { get; init; }
}

public sealed record BlogCategory
{
    public required string Id { get; init; }
    public string Name { get; init; } = "";
    public string? Slug { get; init; }
    public string? Description { get; init; }
}

public sealed record BlogCategoryList
{
    public IReadOnlyList<BlogCategory> Items { get; init; } = [];
}

public sealed record BlogTagList
{
    public IReadOnlyList<string> Items { get; init; } = [];
}

/// <summary>
/// One post and whether this reader may read it. A post behind the paywall comes
/// back <b>cut short</b>, not missing, so a screen that ignores
/// <see cref="IsPaywalled"/> shows a teaser as if it were the article.
/// </summary>
public sealed record BlogPostDetail
{
    public required BlogPost Post { get; init; }

    /// <summary><c>granted</c> or <c>paywall</c>.</summary>
    public string Access { get; init; } = "granted";

    [JsonIgnore]
    public bool IsPaywalled => Access == "paywall";
}

public sealed record BlogComment
{
    public required string Id { get; init; }
    public string Content { get; init; } = "";
    public string? AuthorName { get; init; }
    public string? CreatedAt { get; init; }
}

public sealed record BlogCommentList
{
    public IReadOnlyList<BlogComment> Items { get; init; } = [];
}

public sealed record CommentInput(string Content);

public sealed record PostLikes
{
    public bool Liked { get; init; }

    [JsonPropertyName("likesCount")]
    public int Count { get; init; }
}

/// <summary>A comment waits for the business to approve it unless <see cref="IsApproved"/>.</summary>
public sealed record CommentPosted
{
    public CommentModeration? Moderation { get; init; }

    [JsonIgnore]
    public bool IsApproved => Moderation is { IsApproved: true };
}

public sealed record CommentModeration
{
    public bool IsApproved { get; init; }
}

// ── Reviews of the business ─────────────────────────────────────────────────

/// <summary>
/// A review of the business, from Google, Yelp, Housecall Pro or written in the
/// app. Its words are <see cref="Text"/>, not <c>body</c>.
/// </summary>
public sealed record Review
{
    public required string Id { get; init; }
    public double Rating { get; init; }
    public string? Text { get; init; }
    public string? ReviewerName { get; init; }
    public string? ReviewerImageUrl { get; init; }

    /// <summary><c>google</c>, <c>yelp</c>, <c>housecall_pro</c> or <c>other</c>.</summary>
    public string? Source { get; init; }
    public bool? Verified { get; init; }

    /// <summary>The review on its platform. Check it with <see cref="Reviews.Link"/> before opening it.</summary>
    public string? ReviewUrl { get; init; }
    public IReadOnlyList<string> Photos { get; init; } = [];
    public string? TimeCreated { get; init; }
}

/// <summary>A page of reviews; pass <see cref="NextOffset"/> back for the next page.</summary>
public sealed record ReviewPage
{
    public IReadOnlyList<Review> Items { get; init; } = [];
    public int? NextOffset { get; init; }
    public int TotalCount { get; init; }
}

/// <summary>The page bundle's <c>reviews</c> block: the average and a count per star.</summary>
public sealed record ReviewTotals
{
    public double? Rating { get; init; }
    public int? TotalCount { get; init; }
    public IReadOnlyList<StarCount> Counts { get; init; } = [];
}

public sealed record StarCount
{
    public int Rating { get; init; }
    public int Count { get; init; }
}

// ── Plans ───────────────────────────────────────────────────────────────────

public sealed record SubscriptionPlan
{
    public required string Id { get; init; }
    public string Name { get; init; } = "";

    /// <summary><b>Integer cents.</b> Named <c>amountCents</c>, not <c>priceCents</c>.</summary>
    public int? AmountCents { get; init; }
    public string? Interval { get; init; }
}

public sealed record SubscriptionListResponse
{
    public IReadOnlyList<SubscriptionPlan> Items { get; init; } = [];
}

// ── Forms, sent without the form control ────────────────────────────────────

public sealed record FormSubmitInput(
    IReadOnlyDictionary<string, string> Data,
    string? SubmitterEmail = null,
    string? Source = "windows-app");

public sealed record FormSubmitResult
{
    public bool Ok { get; init; }

    /// <summary>What the form route answers with when it worked.</summary>
    public bool Success { get; init; }
    public string? Reason { get; init; }
    public string? SubmissionId { get; init; }

    /// <summary>An earlier submission with the same idempotency key was returned.</summary>
    public bool Replayed { get; init; }

    [JsonIgnore]
    public bool Succeeded => Ok || Success;
}

// ── Chat ────────────────────────────────────────────────────────────────────

public sealed record ChatMessage
{
    public required string Id { get; init; }
    public string Role { get; init; } = "bot";
    public string Content { get; init; } = "";
    public string? CreatedAt { get; init; }
    public string? AuthorUserId { get; init; }
}

public sealed record ChatMessagesResponse
{
    public IReadOnlyList<ChatMessage> Messages { get; init; } = [];
    public string? Cursor { get; init; }
}

/// <summary>The next poll brings the message itself.</summary>
public sealed record ChatSendResult
{
    public bool Ok { get; init; } = true;
}

public sealed record ChatSendInput
{
    public required string SessionId { get; init; }
    public required string VisitorToken { get; init; }
    public required string Content { get; init; }
    public string Role { get; init; } = "visitor";
}

public sealed record ChatSessionInput(string VisitorToken);

/// <summary>
/// A visitor token is <b>not</b> a session id. Polling with one watches a
/// conversation that doesn't exist, and returns nothing without an error.
/// </summary>
public sealed record ChatSessionResponse
{
    public required string SessionId { get; init; }
    public string Status { get; init; } = "";
    public string VisitorToken { get; init; } = "";
}
