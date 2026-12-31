using System.Collections.ObjectModel;
using System.ComponentModel;
using BusinessDash;

namespace BdStarter;

/// <summary>Something sold alongside a product.</summary>
public sealed class AddonRow : Observable
{
    public AddonRow(ProductAddon addon, Func<AddonRow, Task> add)
    {
        Addon = addon;
        Add = new Command(() => add(this));
    }

    public ProductAddon Addon { get; }
    public string Name => Addon.Name;
    public string? Image => Addon.ImageUrl;
    public string Price => Money.Cents(Addon.PriceCents);
    public bool Added { get; private set; }
    public bool CanAdd => !Added;
    public string Label => Added ? "Added" : "Add";
    public string Spoken => $"{Label} {Addon.Name}";
    public Command Add { get; }

    internal void Mark()
    {
        Added = true;
        Changed();
    }
}

/// <summary>A row of products: related, or viewed lately.</summary>
public sealed class ProductRail(AppState app, string title, IReadOnlyList<SavedProduct> items)
{
    public string Title { get; } = title;
    public IReadOnlyList<SavedProduct> Items { get; } = items;
    public bool Any => Items.Count > 0;
    public Command Open { get; } = new(id =>
    {
        app.Open(new ProductScreen(app, (string)id!));
        return Task.CompletedTask;
    });
}

/// <summary>One product review.</summary>
public sealed class ProductReviewRow(ProductReview review)
{
    public StarsView Stars { get; } = new(review.Rating);
    public string? Title { get; } = review.Title;
    public string? Body { get; } = review.Body;
    public string Byline { get; } = Words.Joined(review.ReviewerName ?? "Customer", Reviews.Date(review.CreatedAt));
}

/// <summary>
/// One product: photos for the chosen style, the styles and options, how many, add to
/// cart, add-ons, features and specs, its reviews, and what else to look at. The rules
/// (what a style costs, which options it has) are <see cref="ProductView"/>'s.
/// </summary>
public sealed class ProductScreen : Screen
{
    private readonly string _id;
    private readonly Dictionary<string, string> _chosen = [];
    private BdException? _error;
    private ProductReviewPage? _reviews;
    private int _reviewLimit = 10;
    private int _photo;
    private int _quantity = 1;

    public ProductScreen(AppState app, string id) : base(app)
    {
        _id = id;
        FewerCommand = new Command(() => { Quantity--; });
        MoreCommand = new Command(() => { Quantity++; });
        AddCommand = new Command(AddToCartAsync);
        ViewCartCommand = new Command(() => App.ShowTab(Tab.Cart));
        MoreReviewsCommand = new Command(ShowMoreReviewsAsync);
        NextPhotoCommand = new Command(() => TurnPhoto(1));
        PreviousPhotoCommand = new Command(() => TurnPhoto(-1));
        app.Wishlist.PropertyChanged += SavedChanged;
        app.Compare.PropertyChanged += SavedChanged;
    }

    public Command FewerCommand { get; }
    public Command MoreCommand { get; }
    public Command AddCommand { get; }
    public Command ViewCartCommand { get; }
    public Command MoreReviewsCommand { get; }
    public Command NextPhotoCommand { get; }
    public Command PreviousPhotoCommand { get; }

    public override string Title => View?.Name ?? "Product";
    public ProductView? View { get; private set; }
    public bool Ready => View is not null;
    public bool Loading => View is null && Notice is null;
    public string? Notice => App.Client is null
        ? Words.NotConnected
        : View is null && _error is { } error
            ? error is BdHttpException { Status: 404 } ? "Product not found." : "Couldn't load this product."
            : null;

    public SaveButtons? Buttons { get; private set; }
    public string? VariantId { get; private set; }

    /// <summary>The style row, when there's more than one.</summary>
    public ChoiceGroup? Styles { get; private set; }

    /// <summary>The rows of options that go with the style.</summary>
    public ObservableCollection<ChoiceGroup> Options { get; } = [];

    public ProductPrice Price => View is { } view && VariantId is { } style
        ? view.Price(style, _chosen)
        : new ProductPrice(null, From: false, Ready: false);
    public string PriceLabel => Price is { Amount: { } amount } price
        ? (price.From ? "From " : "") + Money.Amount(amount)
        : "Unavailable";
    public string? StockNote => Price.Stock is >= 1 and <= 5 ? $"Only {Price.Stock} left" : null;

    public int MaxQuantity => Math.Clamp(Price.Stock ?? 99, 1, 99);
    public int Quantity
    {
        get => _quantity;
        set
        {
            _quantity = Math.Clamp(value, 1, MaxQuantity);
            Changed();
        }
    }

    public bool CanHaveFewer => Quantity > 1;
    public bool CanHaveMore => Quantity < MaxQuantity;
    public string QuantitySpoken => $"Quantity {Quantity}";

    public bool Adding { get; private set; }
    public bool CanAdd => !Adding && Price.Ready;

    /// <summary>Add to cart, or why not.</summary>
    public string AddLabel =>
        Adding ? "Adding…" : Price.Ready ? "Add to cart" : Options.Count > 0 ? "Choose options" : "Unavailable";
    public string? Problem { get; private set; }
    public string? AddedNote { get; private set; }

    public IReadOnlyList<string> Photos { get; private set; } = [];
    public string? Photo => Photos.ElementAtOrDefault(_photo);
    public bool HasPhotos => Photos.Count > 0;
    public bool HasMorePhotos => Photos.Count > 1;
    public string PhotoSpoken => HasMorePhotos ? $"{Title}, photo {_photo + 1} of {Photos.Count}" : Title;
    public string PhotoCount => $"{_photo + 1} / {Photos.Count}";

    public IReadOnlyList<AddonRow> Addons { get; private set; } = [];
    public bool HasAddons => Addons.Count > 0;
    public string AddonsTitle => Addons.FirstOrDefault()?.Addon.GroupLabel ?? "Goes well with";
    public ProductRail? Related { get; private set; }
    public ProductRail? Recent { get; private set; }

    public IReadOnlyList<ProductReviewRow> ReviewRows { get; private set; } = [];
    public bool LoadingReviews { get; private set; }
    public StarsView? ReviewStars => ReviewRows.Count > 0 ? new StarsView(_reviews?.AvgRating ?? 0) : null;
    public string ReviewsLabel => ReviewRows.Count > 0
        ? $"{Words.OneDecimal(_reviews?.AvgRating ?? 0)} · {_reviews?.TotalCount}"
        : LoadingReviews ? "Loading…" : "No reviews yet.";
    public bool HasMoreReviews => _reviews is { } page && page.Items.Count < page.TotalCount && _reviewLimit < 100;
    public string MoreReviewsLabel => LoadingReviews ? "Loading…" : "Show more reviews";
    public bool CanLoadReviews => !LoadingReviews;

    /// <summary>The product's page in the web store. Null without one.</summary>
    public string? Link => App.Settings.SiteUrl.Length == 0 || View is null
        ? null
        : $"{App.Settings.SiteUrl.TrimEnd('/')}/store/{Uri.EscapeDataString(View.Id)}";

    public override async Task ShowAsync()
    {
        if (App.Client is not { } client || View is not null) return;
        var reviews = LoadReviewsAsync();
        _error = await Try(async () => Open(await client.ProductDetailAsync(_id, Closed)));
        Changed();
        await Try(async () => Related = new ProductRail(
            App,
            "You may also like",
            (await client.RelatedProductsAsync(_id, cancel: Closed)).Select(SavedProduct.Of).ToList()));
        await Try(async () => Addons = (await client.ProductAddonsAsync(_id, Closed))
            .Select(addon => new AddonRow(addon, AddAddonAsync)).ToList());
        Changed();
        await reviews;
    }

    private void Open(ProductView view)
    {
        View = view;
        var saved = SavedProduct.Of(view);
        Buttons = new SaveButtons(App, saved);
        App.RecentlyViewed.Add(saved);
        Recent = new ProductRail(
            App, "Recently viewed", App.RecentlyViewed.Items.Where(item => item.Id != view.Id).ToList());
        if (view.Variants.Count > 1)
        {
            Styles = new ChoiceGroup(
                "Style",
                view.Variants.Select(style => new Choice(style.Id, style.Name, style.Available)),
                view.DefaultVariant?.Id,
                ChooseStyle);
        }

        ChooseStyle(view.DefaultVariant?.Id);
    }

    /// <summary>A style: its own photos and options, with nothing chosen yet.</summary>
    private void ChooseStyle(string? id)
    {
        if (View is not { } view) return;
        VariantId = id;
        _chosen.Clear();
        _quantity = 1;
        _photo = 0;
        Problem = AddedNote = null;
        Photos = id is null ? view.Images : view.Gallery(id);
        Options.Clear();
        foreach (var group in id is null ? [] : view.OptionGroups(id))
        {
            Options.Add(new ChoiceGroup(
                group.Title,
                group.Values.Select(value => new Choice(value.Id, value.Value, value.Available)),
                null,
                value => Choose(group.Id, value!)));
        }

        Changed();
    }

    private void Choose(string groupId, string valueId)
    {
        _chosen[groupId] = valueId;
        _quantity = 1;
        AddedNote = null;
        Changed();
    }

    public async Task AddToCartAsync()
    {
        if (App.Client is not { } client || View is not { } view || VariantId is not { } style || !CanAdd) return;
        Adding = true;
        Problem = AddedNote = null;
        Changed();
        var error = await Try(async () => App.NoteCart(await client.CartAddAsync(
            App.VisitorToken, view.Id, Quantity, style, view.ChosenOptions(style, _chosen), Closed)));
        if (error is null) AddedNote = $"Added {view.Name} to your cart.";
        else Problem = Words.Problem(error, "Couldn't add it to your cart. Try again.");
        Adding = false;
        Changed();
    }

    private async Task AddAddonAsync(AddonRow row)
    {
        if (App.Client is not { } client || row.Added) return;
        Problem = null;
        var error = await Try(async () => App.NoteCart(await client.CartAddAsync(
            App.VisitorToken, row.Addon.AddonProductId, variantId: row.Addon.FirstVariantId, cancel: Closed)));
        if (error is null) row.Mark();
        else Problem = Words.Problem(error, $"Couldn't add {row.Name}. Try again.");
        Changed();
    }

    private Task ShowMoreReviewsAsync()
    {
        _reviewLimit = Math.Min(100, _reviewLimit + 10);
        return LoadReviewsAsync();
    }

    /// <summary>The reviews on screen stay while a longer page loads.</summary>
    private async Task LoadReviewsAsync()
    {
        if (App.Client is not { } client) return;
        LoadingReviews = true;
        Changed();
        await Try(async () =>
        {
            _reviews = await client.ProductReviewsAsync(_id, _reviewLimit, Closed);
            ReviewRows = _reviews.Items.Select(review => new ProductReviewRow(review)).ToList();
        });
        LoadingReviews = false;
        Changed();
    }

    private void TurnPhoto(int by)
    {
        if (Photos.Count == 0) return;
        _photo = (_photo + by + Photos.Count) % Photos.Count;
        Changed();
    }

    private void SavedChanged(object? sender, PropertyChangedEventArgs e) => Buttons?.Refresh();

    public override void Close()
    {
        base.Close();
        App.Wishlist.PropertyChanged -= SavedChanged;
        App.Compare.PropertyChanged -= SavedChanged;
    }
}
