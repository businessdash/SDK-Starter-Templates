using System.Globalization;
using System.Text.RegularExpressions;
using BusinessDash;

namespace BdStarter;

/// <summary>The sort and the filters. Prices are dollars, as typed.</summary>
public sealed record StoreFilters(
    string Sort = "featured", double? MinDollars = null, double? MaxDollars = null, int? MinRating = null)
{
    /// <summary>How many filters are on, for the button.</summary>
    public int Count => (MinDollars is null && MaxDollars is null ? 0 : 1) + (MinRating is null ? 0 : 1);
}

/// <summary>A product in the grid.</summary>
public sealed class ProductCard(AppState app, Product product)
{
    public string Name { get; } = product.Name.Length > 0 ? product.Name : "Untitled";
    public string? Image { get; } = product.CoverImage;
    public SaveButtons Buttons { get; } = new(app, SavedProduct.Of(product));
    public Command Open { get; } = new(() => app.Open(new ProductScreen(app, product.Id)));

    public string Price { get; } = product.CheapestPriceCents is { } cents
        ? (product.HasMultipleVariants == true ? "From " : "") + Money.Cents(cents)
        : "View details";

    /// <summary>The price before the sale, struck through.</summary>
    public string? OldPrice { get; } =
        product.IsOnSale == true && product.ComparePriceCents is { } was ? Money.Cents(was) : null;

    /// <summary>"Best seller · New · Sale".</summary>
    public string Badges { get; } = Words.Joined(
        product.IsBestSeller == true ? "Best seller" : null,
        product.IsNew == true ? "New" : null,
        product.IsOnSale == true ? "Sale" : null);

    public StarsView? Stars { get; } = product.ReviewCount > 0 ? new StarsView(product.AvgRating ?? 0) : null;
    public string? ReviewCount { get; } = product.ReviewCount > 0 ? $"({product.ReviewCount})" : null;
    public string? LowStock { get; } = product.IsLowStock == true ? "Low stock" : null;
    public string Spoken => Words.Joined(Name, Price, Badges, Stars?.Spoken, LowStock);
}

/// <summary>The store: search, categories with their counts, a sort and filters, and the
/// grid. The rating at the top opens the business's reviews.</summary>
public sealed partial class StoreScreen : Screen
{
    public static readonly IReadOnlyDictionary<string, string> Sorts = new Dictionary<string, string>
    {
        ["featured"] = "Featured",
        ["newest"] = "Newest",
        ["price-asc"] = "Price: low to high",
        ["price-desc"] = "Price: high to low",
        ["rating-desc"] = "Top rated",
    };

    private readonly TimeSpan _pause;
    private CancellationTokenSource? _load;
    private int _typing;
    private IReadOnlyList<ProductCategory> _categories = [];
    private ReviewTotals? _totals;
    private string _search = "";
    private string? _categoryId;
    private BdException? _error;
    private bool _filtering;
    private string _minText = "";
    private string _maxText = "";

    /// <param name="pause">How long typing has to stop before it searches.</param>
    public StoreScreen(AppState app, TimeSpan? pause = null) : base(app)
    {
        _pause = pause ?? TimeSpan.FromMilliseconds(300);
        app.Wishlist.PropertyChanged += (_, _) => RefreshSaved();
        app.Compare.PropertyChanged += (_, _) => RefreshSaved();
        app.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AppState.Layout)) Changed();
        };
        SortChoices = new ChoiceGroup(
            "Sort", Sorts.Select(sort => new Choice(sort.Key, sort.Value)), "featured", _ => { });
        RatingChoices = new ChoiceGroup(
            "Rating",
            new[] { "4", "3", "2" }.Select(stars => new Choice(stars, $"{stars} stars & up")),
            null,
            _ => { },
            clearable: true);
        RetryCommand = new Command(LoadAsync);
        ClearCommand = new Command(ClearAllAsync);
        ApplyCommand = new Command(ApplyFiltersAsync);
        ClearFiltersCommand = new Command(ClearDraft);
        ToggleFiltersCommand = new Command(() => { Filtering = !Filtering; });
        WishlistCommand = new Command(() => App.Open(new WishlistScreen(App)));
        CompareCommand = new Command(() => App.Open(new CompareScreen(App)));
        ClearPicksCommand = new Command(App.Compare.Clear);
        ReviewsCommand = new Command(() => App.Open(new ReviewsScreen(App)));
    }

    public override string Title => "Shop";
    public Command RetryCommand { get; }
    public Command ClearCommand { get; }
    public Command ApplyCommand { get; }
    public Command ClearFiltersCommand { get; }
    public Command ToggleFiltersCommand { get; }
    public Command WishlistCommand { get; }
    public Command CompareCommand { get; }
    public Command ClearPicksCommand { get; }
    public Command ReviewsCommand { get; }

    public ProductListing? Listing { get; private set; }
    public IReadOnlyList<ProductCard> Products { get; private set; } = [];
    public ChoiceGroup? Categories { get; private set; }
    public StoreFilters Filters { get; private set; } = new();
    public bool Loading { get; private set; }

    public string Search
    {
        get => _search;
        set { if (Set(ref _search, value)) _ = SearchSoonAsync(); }
    }

    // The filter panel. Its boxes apply together, so the list doesn't reload on every
    // digit of a price.
    public bool Filtering { get => _filtering; set { if (Set(ref _filtering, value)) Changed(); } }

    /// <summary>The filters open over the store. With room, they're always beside it instead.</summary>
    public bool ShowsFilterSheet => Filtering && !App.Layout.FiltersBeside;
    public string MinText { get => _minText; set => Set(ref _minText, value); }
    public string MaxText { get => _maxText; set => Set(ref _maxText, value); }
    public ChoiceGroup SortChoices { get; }
    public ChoiceGroup RatingChoices { get; }
    public string MinLabel =>
        Listing?.PriceRange?.MinDollars is { } low ? $"Lowest price (from ${Math.Floor(low):0})" : "Lowest price";
    public string MaxLabel =>
        Listing?.PriceRange?.MaxDollars is { } high ? $"Highest price (up to ${Math.Ceiling(high):0})" : "Highest price";

    /// <summary>Instead of the grid: not connected, or the first load failed.</summary>
    public string? Notice => App.Client is null
        ? Words.NotConnected
        : Listing is null && _error is { } error ? Words.LoadProblem(error, "store") : null;
    public bool CanRetry => App.Client is not null && Notice is not null;
    public bool FirstLoad => Notice is null && Listing is null;
    public bool Ready => Listing is not null;
    public string CountLabel => Words.Count(Products.Count, "product", "products");
    public string? UpdateProblem => Ready && _error is not null ? "Couldn't update. Try again." : null;
    public string FiltersLabel =>
        (Filters.Count > 0 ? $"Filters ({Filters.Count})" : "Filters") + $" · {Sorts[Filters.Sort]}";
    private bool Narrowed => _search.Trim().Length > 0 || _categoryId is not null || Filters.Count > 0;
    public string? Empty => Ready && Products.Count == 0 ? Narrowed ? "No matches" : "No products yet" : null;
    public bool CanClear => Empty is not null && Narrowed;

    public string WishlistLabel => App.Wishlist.Count == 0 ? "Wishlist" : $"Wishlist ({App.Wishlist.Count})";
    public string PicksLabel => $"{App.Compare.Count} of {App.Compare.Limit} picked to compare";
    public bool HasPicks => App.Compare.Count > 0;
    public bool CanCompare => App.Compare.Count >= 2;
    public string CompareLabel => CanCompare ? "Compare" : "Pick one more";

    public bool HasRating => _totals is { Rating: not null, TotalCount: > 0 };
    public StarsView Rating => new(_totals?.Rating ?? 0);
    public string RatingLabel => HasRating
        ? $"{Words.OneDecimal(_totals!.Rating!.Value)} · {Words.Count(_totals.TotalCount!.Value, "review", "reviews")}"
        : "";

    public override async Task ShowAsync()
    {
        if (App.Client is not { } client || Ready || Loading) return;
        var listing = LoadAsync();
        await Try(async () => _categories = await client.CategoriesAsync(Closed));
        ArrangeCategories();
        await Try(async () => _totals = await client.ReviewTotalsAsync(Closed));
        Changed();
        await listing;
    }

    /// <summary>The list for the search and filters as they are now. A newer one cancels an
    /// older one, so answers never arrive out of order.</summary>
    public async Task LoadAsync()
    {
        if (App.Client is not { } client) return;
        _load?.Cancel();
        using var load = CancellationTokenSource.CreateLinkedTokenSource(Closed);
        _load = load;
        Loading = true;
        _error = null;
        Changed();
        try
        {
            var error = await Try(async () =>
            {
                var listing = await client.ProductListingAsync(
                    _search.Trim() is { Length: > 0 } search ? search : null,
                    _categoryId,
                    SavedProduct.ToCents(Filters.MinDollars),
                    SavedProduct.ToCents(Filters.MaxDollars),
                    Filters.MinRating,
                    Filters.Sort,
                    cancel: load.Token);
                if (_load != load) return;
                Listing = listing;
                Products = listing.Items.Select(product => new ProductCard(App, product)).ToList();
                ArrangeCategories();
            });
            if (_load == load) _error = error;
        }
        catch (OperationCanceledException)
        {
            // A newer one took over, or the app closed.
        }
        finally
        {
            if (_load == load)
            {
                _load = null;
                Loading = false;
                Changed();
            }
        }
    }

    private async Task SearchSoonAsync()
    {
        var turn = ++_typing;
        await Task.Delay(_pause);
        if (turn == _typing) await LoadAsync();
    }

    public Task ApplyFiltersAsync()
    {
        var (low, high) = (ReadDollars(MinText), ReadDollars(MaxText));
        if (low > high) (low, high) = (high, low);
        Filters = new StoreFilters(
            SortChoices.SelectedId ?? "featured",
            low,
            high,
            RatingChoices.SelectedId is { } stars ? int.Parse(stars, CultureInfo.InvariantCulture) : null);
        MinText = DollarsText(low);
        MaxText = DollarsText(high);
        Filtering = false;
        return LoadAsync();
    }

    private void ClearDraft()
    {
        MinText = MaxText = "";
        RatingChoices.Select(null);
    }

    public Task ClearAllAsync()
    {
        _typing++;
        _search = "";
        _categoryId = null;
        Categories?.Select(null);
        ClearDraft();
        Filters = new StoreFilters(Filters.Sort);
        return LoadAsync();
    }

    /// <summary>"All", then each category that has something in it for this search.</summary>
    private void ArrangeCategories()
    {
        var counts = Listing?.CategoryCounts;
        int Count(ProductCategory category) => counts?.GetValueOrDefault(category.Id) ?? 0;
        var shown = _categories.Where(category => category.Id == _categoryId || Count(category) > 0).ToList();
        string Label(ProductCategory category) => $"{category.Name} {Count(category)}";
        if (Categories is { } group
            && group.Items.Skip(1).Select(item => item.Id).SequenceEqual(shown.Select(category => category.Id)))
        {
            // The same row with new counts: the keyboard keeps its place.
            foreach (var (item, category) in group.Items.Skip(1).Zip(shown)) item.Label = Label(category);
        }
        else
        {
            Categories = shown.Count == 0
                ? null
                : new ChoiceGroup(
                    "Category",
                    [new Choice(null, "All"), .. shown.Select(category => new Choice(category.Id, Label(category)))],
                    _categoryId,
                    id =>
                    {
                        _categoryId = id;
                        _ = LoadAsync();
                    },
                    clearable: true);
        }

        Changed();
    }

    private void RefreshSaved()
    {
        foreach (var card in Products) card.Buttons.Refresh();
        Changed();
    }

    private static double? ReadDollars(string text) =>
        double.TryParse(
            NotNumber().Replace(text, ""),
            NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture,
            out var value) && value < 10_000_000
            ? value
            : null;

    private static string DollarsText(double? value) => value is not { } dollars
        ? ""
        : dollars.ToString(dollars == Math.Floor(dollars) ? "0" : "0.00", CultureInfo.InvariantCulture);

    [GeneratedRegex(@"[$,\s]")]
    private static partial Regex NotNumber();
}
