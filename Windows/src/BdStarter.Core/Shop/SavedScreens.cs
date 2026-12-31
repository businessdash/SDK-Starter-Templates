using System.ComponentModel;
using BusinessDash;

namespace BdStarter;

/// <summary>The products saved with the heart, kept on this computer.</summary>
public sealed class WishlistScreen : Screen
{
    public WishlistScreen(AppState app) : base(app)
    {
        OpenCommand = new Command(id =>
        {
            App.Open(new ProductScreen(App, (string)id!));
            return Task.CompletedTask;
        });
        RemoveCommand = new Command(id =>
        {
            App.Wishlist.Remove((string)id!);
            return Task.CompletedTask;
        });
        app.Wishlist.PropertyChanged += ListChanged;
        Page = new PageItems(this);
        Page.Show(Items);
    }

    public override string Title => "Wishlist";
    public PageItems Page { get; }
    public Command OpenCommand { get; }
    public Command RemoveCommand { get; }
    public IReadOnlyList<SavedProduct> Items => App.Wishlist.Items;
    public bool IsEmpty => Items.Count == 0;

    private void ListChanged(object? sender, PropertyChangedEventArgs e)
    {
        Page.Show(Items);
        Changed();
    }

    public override void Close()
    {
        base.Close();
        App.Wishlist.PropertyChanged -= ListChanged;
    }
}

/// <summary>A product in the comparison.</summary>
public sealed record CompareColumn(string Id, string Name, string? Image)
{
    public string RemoveSpoken => $"Remove {Name}";
}

/// <summary>One line of the comparison: a value per product, in the products' order.</summary>
public sealed record CompareRow(string Label, IReadOnlyList<string> Values);

/// <summary>Up to four products side by side: price, rating, category, styles, and every
/// spec any of them has.</summary>
public sealed class CompareScreen : Screen
{
    private List<(ProductView View, ProductReviewPage? Reviews)>? _loaded;

    public CompareScreen(AppState app) : base(app)
    {
        OpenCommand = new Command(id =>
        {
            App.Open(new ProductScreen(App, (string)id!));
            return Task.CompletedTask;
        });
        RemoveCommand = new Command(id =>
        {
            App.Compare.Remove((string)id!);
            _loaded?.RemoveAll(item => item.View.Id == (string)id!);
            Arrange();
            return Task.CompletedTask;
        });
        ClearCommand = new Command(() =>
        {
            App.Compare.Clear();
            _loaded = [];
            Arrange();
        });
    }

    public override string Title => "Compare";
    public Command OpenCommand { get; }
    public Command RemoveCommand { get; }
    public Command ClearCommand { get; }
    public IReadOnlyList<CompareColumn> Columns { get; private set; } = [];
    public IReadOnlyList<CompareRow> Rows { get; private set; } = [];
    public bool Ready => Columns.Count > 0;
    public bool Loading => Notice is null && !Ready;
    public string? Notice => App.Client is null
        ? Words.NotConnected
        : App.Compare.Count == 0
            ? "Nothing to compare. Pick Compare on up to four products."
            : _loaded is { Count: 0 } ? "Couldn't load these products." : null;

    public override async Task ShowAsync()
    {
        if (App.Client is not { } client || _loaded is not null) return;
        async Task<(ProductView, ProductReviewPage?)?> Load(string id)
        {
            ProductView? view = null;
            ProductReviewPage? reviews = null;
            // A product that can't be loaded drops out rather than failing the table.
            if (await Try(async () => view = await client.ProductDetailAsync(id, Closed)) is not null) return null;
            await Try(async () => reviews = await client.ProductReviewsAsync(id, 1, Closed));
            return (view!, reviews);
        }

        var all = await Task.WhenAll(App.Compare.Items.Select(item => Load(item.Id)));
        _loaded = all.OfType<(ProductView, ProductReviewPage?)>().ToList();
        Arrange();
    }

    private void Arrange()
    {
        var items = _loaded ?? [];
        CompareRow Row(string label, Func<(ProductView View, ProductReviewPage? Reviews), string?> value) =>
            new(label, items.Select(item => value(item) is { Length: > 0 } text ? text : "None").ToList());
        // Every spec's label, in the order first met.
        var labels = items.SelectMany(item => item.View.Specs).SelectMany(group => group.Rows)
            .Select(row => row.Label).Distinct();
        Columns = items.Select(item => new CompareColumn(
            item.View.Id, item.View.Name, item.View.Images.FirstOrDefault())).ToList();
        Rows =
        [
            Row("Price", item => Money.Amount(item.View.DefaultVariant?.Price)),
            Row("Rating", item => item.Reviews is { TotalCount: > 0 } page
                ? $"{Words.OneDecimal(page.AvgRating ?? 0)} stars ({page.TotalCount})"
                : "No reviews"),
            Row("Category", item => item.View.CategoryName),
            Row("Options", item => string.Join(", ", item.View.Variants.Select(style => style.Name))),
            .. labels.Select(label => Row(label, item => item.View.Specs
                .SelectMany(group => group.Rows).FirstOrDefault(row => row.Label == label)?.Value)),
        ];
        Changed();
    }
}
