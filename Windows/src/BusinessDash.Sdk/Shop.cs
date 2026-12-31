using System.Text.Json;

namespace BusinessDash;

// The product page's rules: which photos show for a style, the option groups
// (Size…) that apply to it, what "from $40" means, and what goes on the cart
// line. Every BusinessDash starter answers the same way.
//
// Money: product cards carry integer CENTS (CheapestPriceCents); variants,
// options and cart lines carry DOLLARS. Each value says which.

/// <summary>A style of a product (a colour, a model).</summary>
/// <param name="Price"><b>Dollars.</b></param>
/// <param name="Stock">Null: not tracked.</param>
public sealed record ProductVariant(string Id, string Name, double? Price, int? Stock, bool Available);

/// <summary>One choice in an option group: "M" in Size.</summary>
/// <param name="Price"><b>Dollars</b>, added to the option total.</param>
public sealed record OptionValue(string Id, string TitleId, string Value, double Price, int? Stock, bool Available);

public sealed record OptionGroup(string Id, string Title, IReadOnlyList<OptionValue> Values);

public sealed record SpecRow(string Label, string Value);

public sealed record SpecGroup(string Name, IReadOnlyList<SpecRow> Rows);

/// <summary>The price shown for a style and the options chosen so far.</summary>
/// <param name="Amount"><b>Dollars</b>; null when there is nothing to buy.</param>
/// <param name="From">Options are still being chosen, and this is the lowest it can be.</param>
/// <param name="Ready">Every option group has a choice and the choice can be bought.</param>
public sealed record ProductPrice(double? Amount, bool From, bool Ready, int? Stock = null);

/// <summary>Where a price in a price release stands.</summary>
public enum PriceReleaseTierState
{
    /// <summary>A state this version of the library doesn't know.</summary>
    Unknown,

    /// <summary>Every one at this price has been bought.</summary>
    Sold,

    /// <summary>The price checkout charges now.</summary>
    Open,

    /// <summary>A later price, not reached yet.</summary>
    Upcoming,
}

/// <summary>One price in a price release: "First 500 founders" at $29.99.</summary>
/// <param name="PriceCents"><b>Cents.</b></param>
/// <param name="Quantity">How many the price is for. Null on a last price that stays open.</param>
/// <param name="Remaining">How many are left at this price. Null when there is no limit.</param>
public sealed record PriceReleaseTier(
    string Label, int PriceCents, int? Quantity, int? Remaining, PriceReleaseTierState State)
{
    /// <summary>Read the server's word for a state. One it doesn't know is
    /// <see cref="PriceReleaseTierState.Unknown"/>, never an error.</summary>
    public static PriceReleaseTierState ParseState(string? raw) => raw switch
    {
        "sold" => PriceReleaseTierState.Sold,
        "open" => PriceReleaseTierState.Open,
        "upcoming" => PriceReleaseTierState.Upcoming,
        _ => PriceReleaseTierState.Unknown,
    };
}

/// <summary>
/// A running price release on a product: a ladder of prices sold in order ("first
/// 500 at $29.99, then $34.99"). <see cref="Tiers"/> is the whole ladder; the rest
/// is the price checkout charges now.
/// </summary>
/// <param name="Currency">Lowercase, as the server sends it: "usd".</param>
/// <param name="PriceCents"><b>Cents.</b> What checkout charges for one, whichever style or options are chosen.</param>
/// <param name="Remaining">How many are left at this price. Null when there is no limit.</param>
public sealed record PriceRelease(
    string Name, string Currency, string Label, int PriceCents, int? Remaining, IReadOnlyList<PriceReleaseTier> Tiers)
{
    /// <summary>The price in <b>dollars</b>, as variants and options carry theirs.</summary>
    public double Price => PriceCents / 100.0;

    /// <summary>
    /// Read a product's <c>priceRelease</c>. Null when there is none or it has no
    /// numeric <c>priceCents</c>; a price in the ladder without one is left out.
    /// </summary>
    public static PriceRelease? From(JsonElement? json)
    {
        if (json is not { ValueKind: JsonValueKind.Object } release) return null;
        if (ShopJson.Whole(release, "priceCents") is not { } priceCents) return null;
        return new PriceRelease(
            ShopJson.Text(release, "name"),
            ShopJson.Text(release, "currency") is { Length: > 0 } currency ? currency : "usd",
            ShopJson.Text(release, "label"),
            priceCents,
            ShopJson.Whole(release, "remaining"),
            [
                .. ShopJson.Records(release, "tiers")
                    .Where(tier => ShopJson.Whole(tier, "priceCents") is not null)
                    .Select(tier => new PriceReleaseTier(
                        ShopJson.Text(tier, "label"),
                        ShopJson.Whole(tier, "priceCents")!.Value,
                        ShopJson.Whole(tier, "quantity"),
                        ShopJson.Whole(tier, "remaining"),
                        PriceReleaseTier.ParseState(ShopJson.Text(tier, "state")))),
            ]);
    }
}

/// <summary>A <c>storefront/products/{id}</c> answer, shaped for the product page.</summary>
public sealed class ProductView
{
    private sealed record OptionTitle(string Id, string Title, string? VariantId);

    private sealed record VariantImage(string VariantId, string Url, double Order);

    private static readonly string[] SizeOrder =
        ["XXS", "2XS", "XS", "S", "SM", "M", "MD", "L", "LG", "XL", "2XL", "XXL", "3XL", "4XL"];

    private IReadOnlyList<VariantImage> _variantImages = [];
    private IReadOnlyList<OptionTitle> _optionTitles = [];

    private ProductView()
    {
    }

    public string Id { get; private init; } = "";
    public string Name { get; private init; } = "";
    public string Description { get; private init; } = "";
    public string? CategoryId { get; private init; }
    public string? CategoryName { get; private init; }

    /// <summary>The product's own photos, in order.</summary>
    public IReadOnlyList<string> Images { get; private init; } = [];
    public IReadOnlyList<ProductVariant> Variants { get; private init; } = [];
    public IReadOnlyList<OptionValue> OptionValues { get; private init; } = [];
    public IReadOnlyList<string> Features { get; private init; } = [];
    public IReadOnlyList<SpecGroup> Specs { get; private init; } = [];

    /// <summary>
    /// The product's running price release, or null. While it runs, checkout
    /// charges its price, not a style's or an option's own, and
    /// <see cref="Price"/> answers the same.
    /// </summary>
    public PriceRelease? PriceRelease { get; private init; }

    /// <summary>The style a page opens on: the first one that can be bought.</summary>
    public ProductVariant? DefaultVariant =>
        Variants.FirstOrDefault(variant => variant.Available) ?? Variants.FirstOrDefault();

    /// <summary>The photos for a style: its own when it has any, else the product's.</summary>
    public IReadOnlyList<string> Gallery(string variantId)
    {
        // OrderBy is stable: photos with the same order keep theirs.
        var own = _variantImages.Where(image => image.VariantId == variantId).OrderBy(image => image.Order).ToList();
        return own.Count > 0 ? [.. own.Select(image => image.Url)] : Images;
    }

    /// <summary>The option groups (Size, Colour…) that apply to a style. Sizes go smallest first.</summary>
    public IReadOnlyList<OptionGroup> OptionGroups(string variantId)
    {
        var groups = new List<OptionGroup>();
        foreach (var title in _optionTitles)
        {
            if (title.VariantId is not null && title.VariantId != variantId) continue;
            var values = OptionValues.Where(value => value.TitleId == title.Id);
            if (title.Title.Equals("size", StringComparison.OrdinalIgnoreCase)
                || title.Title.Equals("sizes", StringComparison.OrdinalIgnoreCase))
            {
                // Sizes it doesn't know keep their order, after the ones it does.
                values = values.OrderBy(value =>
                    Array.IndexOf(SizeOrder, value.Value.ToUpperInvariant()) is >= 0 and var at ? at : SizeOrder.Length);
            }

            var list = values.ToList();
            if (list.Count > 0) groups.Add(new OptionGroup(title.Id, title.Title, list));
        }

        return groups;
    }

    /// <summary>
    /// The price for a style and the options chosen so far
    /// (<paramref name="chosen"/> maps an option group's id to a value's id).
    /// </summary>
    /// <remarks>
    /// While a price release runs, the amount is the release's price whichever
    /// style and options are chosen, because that is what checkout charges. What
    /// can be bought, and the stock, are worked out as without one.
    /// </remarks>
    public ProductPrice Price(string variantId, IReadOnlyDictionary<string, string> chosen)
    {
        var variant = Variants.LastOrDefault(each => each.Id == variantId);
        if (variant is not { Available: true }) return new ProductPrice(null, From: false, Ready: false, Stock: 0);
        var groups = OptionGroups(variantId);
        var release = PriceRelease?.Price;
        if (groups.Count == 0) return new ProductPrice(release ?? variant.Price, From: false, Ready: true, variant.Stock);

        var picks = groups.Select(group => Pick(group, chosen)).OfType<OptionValue>().ToList();
        if (picks.Count < groups.Count)
        {
            if (release is not null) return new ProductPrice(release, From: false, Ready: false);
            var lowest = groups.Sum(group =>
                group.Values.Where(value => value.Available).Select(value => value.Price).DefaultIfEmpty(0).Min());
            return new ProductPrice(lowest, From: true, Ready: false);
        }

        if (picks.Any(value => !value.Available)) return new ProductPrice(null, From: false, Ready: false, Stock: 0);
        return new ProductPrice(
            release ?? picks.Sum(value => value.Price), From: false, Ready: true, picks.Min(value => value.Stock));
    }

    /// <summary>The chosen options as the cart line's <c>options</c> (<c>{"Size": "M"}</c>), or null when none apply.</summary>
    public IReadOnlyDictionary<string, string>? ChosenOptions(
        string variantId, IReadOnlyDictionary<string, string> chosen)
    {
        var options = new Dictionary<string, string>();
        foreach (var group in OptionGroups(variantId))
        {
            if (Pick(group, chosen) is { } value) options[group.Title] = value.Value;
        }

        return options.Count > 0 ? options : null;
    }

    private static OptionValue? Pick(OptionGroup group, IReadOnlyDictionary<string, string> chosen) =>
        chosen.TryGetValue(group.Id, out var id) ? group.Values.FirstOrDefault(value => value.Id == id) : null;

    /// <summary>Read a product answer. Missing or odd fields read as empty, never as an error.</summary>
    public static ProductView From(JsonElement json)
    {
        static string? Some(string text) => text.Length > 0 ? text : null;

        var specs = json.At("specifications");
        var images = ShopJson.Texts(json.At("images"));
        if (images.Count == 0)
        {
            images =
            [
                .. ShopJson.Records(json, "productImages")
                    .Where(image => ShopJson.Text(image, "url").Length > 0)
                    .OrderBy(image => ShopJson.Number(image, "order") ?? 0)
                    .Select(image => ShopJson.Text(image, "url")),
            ];
        }

        return new ProductView
        {
            Id = ShopJson.Text(json, "id"),
            Name = Some(ShopJson.Text(json, "name")) ?? "Untitled",
            Description = ShopJson.Text(json, "description"),
            CategoryId = Some(ShopJson.Text(json, "categoryId")),
            CategoryName = json.At("category") is { } category ? Some(ShopJson.Text(category, "name")) : null,
            Images = images,
            Variants =
            [
                .. ShopJson.Records(json, "variants").Select(variant => new ProductVariant(
                    ShopJson.Text(variant, "id"),
                    Some(ShopJson.Text(variant, "name")) ?? "Default",
                    ShopJson.Number(variant, "price"),
                    ShopJson.Whole(variant, "stock"),
                    ShopJson.CanBuy(variant))),
            ],
            _variantImages =
            [
                .. ShopJson.Records(json, "variantImages")
                    .Select(image => new VariantImage(
                        ShopJson.Text(image, "variantId"),
                        ShopJson.Text(image, "url"),
                        ShopJson.Number(image, "order") ?? 0))
                    .Where(image => image.Url.Length > 0),
            ],
            _optionTitles =
            [
                .. ShopJson.Records(json, "crossVariantTitles").Select(title => new OptionTitle(
                    ShopJson.Text(title, "id"), ShopJson.Text(title, "title"), Some(ShopJson.Text(title, "variantId")))),
            ],
            OptionValues =
            [
                .. ShopJson.Records(json, "crossVariants").Select(option => new OptionValue(
                    ShopJson.Text(option, "id"),
                    ShopJson.Text(option, "crossVariantTitleId"),
                    ShopJson.Text(option, "value"),
                    ShopJson.Number(option, "price") ?? 0,
                    ShopJson.Whole(option, "stock"),
                    ShopJson.CanBuy(option))),
            ],
            Features = ShopJson.Texts(specs.At("features")),
            Specs =
            [
                .. ShopJson.Records(specs, "groups")
                    .Select(group => new SpecGroup(
                        ShopJson.Text(group, "name"),
                        [
                            .. ShopJson.Records(group, "rows")
                                .Select(row => new SpecRow(ShopJson.Text(row, "label"), ShopJson.Text(row, "value")))
                                .Where(row => row.Label.Length > 0 && row.Value.Length > 0),
                        ]))
                    .Where(group => group.Name.Length > 0 && group.Rows.Count > 0),
            ],
            PriceRelease = PriceRelease.From(json.At("priceRelease")),
        };
    }
}

/// <summary>Reads that never fail: a field of the wrong type is a missing one.</summary>
internal static class ShopJson
{
    internal static string Text(JsonElement json, string key) => json.Text(key)?.Trim() ?? "";

    internal static double? Number(JsonElement json, string key) =>
        json.At(key) is { ValueKind: JsonValueKind.Number } value
        && value.TryGetDouble(out var number) && double.IsFinite(number)
            ? number
            : null;

    internal static int? Whole(JsonElement json, string key) => Number(json, key) is { } number ? (int)number : null;

    internal static IEnumerable<JsonElement> Records(JsonElement? json, string key) =>
        json.At(key).Items().Where(item => item.ValueKind == JsonValueKind.Object);

    internal static IReadOnlyList<string> Texts(JsonElement? list) =>
        [.. list.Items().Select(item => item.Text()?.Trim()).OfType<string>().Where(text => text.Length > 0)];

    /// <summary>On sale and not sold out. No stock number means it isn't tracked.</summary>
    internal static bool CanBuy(JsonElement json) =>
        json.At("isLive") is not { ValueKind: JsonValueKind.False } && Whole(json, "stock") != 0;
}
