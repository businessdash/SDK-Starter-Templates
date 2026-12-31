using System.Text.Json;
using BusinessDash;

namespace BdStarter;

/// <summary>A product kept on this computer: saved, picked to compare, or viewed lately.</summary>
public sealed record SavedProduct(string Id, string Name, string? Image, int? PriceCents)
{
    public string Title => Name.Length > 0 ? Name : "Untitled";
    public string Price => Money.Cents(PriceCents);

    public static SavedProduct Of(Product product) =>
        new(product.Id, product.Name, product.CoverImage, product.CheapestPriceCents);

    public static SavedProduct Of(ProductView product) =>
        new(product.Id, product.Name, product.Images.FirstOrDefault(), ToCents(product.DefaultVariant?.Price));

    public static SavedProduct Of(RelatedProduct product) =>
        new(product.Id, product.Name, product.CoverImageUrl, ToCents(product.MinPriceDollars));

    internal static int? ToCents(double? dollars) =>
        dollars is { } value ? (int)Math.Round(value * 100, MidpointRounding.AwayFromZero) : null;
}

/// <summary>A list of products kept on this computer, up to a limit.</summary>
public sealed class SavedList : Observable
{
    private readonly string _key;
    private readonly ILocalStore _store;

    public SavedList(string key, int limit, ILocalStore store)
    {
        _key = key;
        _store = store;
        Limit = limit;
        Items = Load();
    }

    public int Limit { get; }

    /// <summary>A new list each time it changes.</summary>
    public IReadOnlyList<SavedProduct> Items { get; private set; }
    public int Count => Items.Count;
    public bool IsFull => Count >= Limit;
    public bool Contains(string id) => Items.Any(item => item.Id == id);

    /// <summary>Added at the end if it wasn't there, removed if it was. A full list takes nothing more.</summary>
    public void Toggle(SavedProduct product)
    {
        if (Contains(product.Id)) Remove(product.Id);
        else if (!IsFull) Save([.. Items, product]);
    }

    /// <summary>First in the list, once. The oldest drops off past the limit.</summary>
    public void Add(SavedProduct product) =>
        Save([.. Items.Where(item => item.Id != product.Id).Prepend(product).Take(Limit)]);

    public void Remove(string id) => Save([.. Items.Where(item => item.Id != id)]);

    public void Clear() => Save([]);

    private void Save(IReadOnlyList<SavedProduct> items)
    {
        Items = items;
        _store.Set(_key, JsonSerializer.Serialize(items));
        Changed();
    }

    private List<SavedProduct> Load()
    {
        try
        {
            return (JsonSerializer.Deserialize<List<SavedProduct?>>(_store.Get(_key) ?? "[]") ?? [])
                .OfType<SavedProduct>()
                .Where(item => !string.IsNullOrEmpty(item.Id) && item.Name is not null)
                .Take(Limit).ToList();
        }
        catch (JsonException)
        {
            return [];
        }
    }
}

/// <summary>A product's Save and Compare buttons.</summary>
public sealed class SaveButtons(AppState app, SavedProduct product) : Observable
{
    public bool Saved
    {
        get => app.Wishlist.Contains(product.Id);
        set { if (value != Saved) app.Wishlist.Toggle(product); }
    }

    public bool Comparing
    {
        get => app.Compare.Contains(product.Id);
        set { if (value != Comparing) app.Compare.Toggle(product); }
    }

    public bool CanCompare => Comparing || !app.Compare.IsFull;
    public string SaveLabel => Saved ? "Saved" : "Save";
    public string CompareLabel => Comparing ? "Comparing" : "Compare";
    public string SaveSpoken => $"{(Saved ? "Remove from wishlist" : "Save to wishlist")}: {product.Title}";
    public string CompareSpoken =>
        CanCompare ? $"{(Comparing ? "Remove from compare" : "Compare")}: {product.Title}" : "Compare holds four products";

    public void Refresh() => Changed();
}
