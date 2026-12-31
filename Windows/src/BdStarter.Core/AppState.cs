using System.Collections.ObjectModel;
using BusinessDash;
using BusinessDash.SignIn;
// [bd:devicestore]
using BdStarter.DeviceStore;
// [/bd:devicestore]

namespace BdStarter;

public enum Tab { Shop, Cart, Blog, Chat, Form, Quiz, Account }

/// <summary>A row in the navigation.</summary>
public sealed class Section(Tab tab, string icon) : Observable
{
    private int _badge;
    private bool _selected;

    public Tab Tab { get; } = tab;
    public string Label { get; } = tab.ToString();

    /// <summary>One of <see cref="Icons"/>.</summary>
    public string Icon { get; } = icon;
    public int Badge { get => _badge; set { if (Set(ref _badge, value)) Changed(); } }
    public bool HasBadge => Badge > 0;
    public bool Selected { get => _selected; internal set => Set(ref _selected, value); }
    public string Spoken => HasBadge ? $"{Label}, {Words.Count(Badge, "item", "items")}" : Label;
}

/// <summary>
/// What every screen shares: the client, the cart's visitor id, where the person is,
/// the saved lists, the cart's badge and who's signed in.
/// </summary>
public sealed class AppState : Observable
{
    private readonly Dictionary<Tab, Screen> _roots = [];
    private readonly HttpMessageHandler? _handler;
    private Layout _layout = Layout.For(1100);

    /// <param name="handler">Tests pass their own; the app leaves it out.</param>
    /// <param name="openLink">Tests pass their own; the app leaves it out.</param>
    public AppState(
        AppSettings settings,
        ILocalStore store,
        ISecretBox secrets,
        HttpMessageHandler? handler = null,
        Func<string, bool>? openLink = null)
    {
        Settings = settings;
        _handler = handler;
        OpenLink = openLink ?? Links.Open;
        if (settings.IsConfigured)
        {
            Client = new BdClient(settings.Host, settings.PublishableKey, settings.SiteId, handler, settings.Origin);
        }

        // Made here and kept, so the cart is still there next time. It isn't a secret.
        VisitorToken = store.Get("visitor") ?? Guid.NewGuid().ToString();
        store.Set("visitor", VisitorToken);

        Wishlist = new SavedList("wishlist", 60, store);
        Compare = new SavedList("compare", 4, store);
        RecentlyViewed = new SavedList("recently-viewed", 12, store);
        Account = new AccountViewModel(Client, new SessionStore(store, secrets));
        Sections =
        [
            new Section(Tab.Shop, Icons.Shop),
            new Section(Tab.Cart, Icons.Cart),
            new Section(Tab.Blog, Icons.Blog),
            new Section(Tab.Chat, Icons.Chat),
            new Section(Tab.Form, Icons.Form),
            new Section(Tab.Quiz, Icons.Quiz),
            new Section(Tab.Account, Icons.Account),
        ];
        BackCommand = new Command(() => { Back(); });
        ShowTabCommand = new Command(tab =>
        {
            ShowTab((Tab)tab!);
            return Task.CompletedTask;
        });
        Current = Root(Tab.Shop);
        Sections[0].Selected = true;
    }

    public AppSettings Settings { get; }

    /// <summary>A build someone is working on: it says what's left to set up. A customer's never does.</summary>
    public bool Development { get; init; }
    public string? SetupNotice => Development ? Settings.Problem : null;

    /// <summary>Null until the settings have a site id and a key.</summary>
    public BdClient? Client { get; }
    public string VisitorToken { get; }
    public AccountViewModel Account { get; }
    public SavedList Wishlist { get; }
    public SavedList Compare { get; }
    public SavedList RecentlyViewed { get; }

    // [bd:devicestore]
    /// <summary>The records each customer last read, and the submissions BusinessDash
    /// doesn't have yet. Null keeps nothing.</summary>
    public OfflineStore? DeviceStore
    {
        get => Account.DeviceStore;
        init => Account.DeviceStore = value;
    }

    // [/bd:devicestore]
    /// <summary>How the screens are laid out. The window sets it as it's resized.</summary>
    public Layout Layout { get => _layout; private set => Set(ref _layout, value); }

    /// <summary>Opens a web, mail or phone address outside the app. False when it couldn't.</summary>
    public Func<string, bool> OpenLink { get; }

    public IReadOnlyList<Section> Sections { get; }
    public Command BackCommand { get; }
    public Command ShowTabCommand { get; }

    public Tab Tab { get; private set; }

    /// <summary>The screens opened over the section.</summary>
    public ObservableCollection<Screen> Stack { get; } = [];
    public Screen Current { get; private set; }
    public bool CanGoBack => Stack.Count > 0;
    public int CartCount => Sections[(int)Tab.Cart].Badge;

    /// <summary>For the app's sign-in screen. Null until the settings are in.</summary>
    public IBdSignInBackend? SignInBackend() => Client is null
        ? null
        : BdServerSignInBackend.BusinessDash(Settings.PublishableKey, Settings.Host, Settings.Origin, _handler);

    /// <summary>What to do once the window is up: who's signed in, and what's in the cart.</summary>
    public async Task StartAsync()
    {
        var first = ShowAsync(Current);
        await Account.RestoreAsync();
        await RefreshCartAsync();
        await first;
    }

    /// <param name="width">The inside of the window.</param>
    /// <param name="textScale">Windows' text size setting.</param>
    public void Resize(double width, double textScale) => Layout = Layout.For(width, textScale);

    public async Task RefreshCartAsync()
    {
        if (Client is null) return;
        try
        {
            NoteCart(await Client.CartAsync(VisitorToken));
        }
        catch (BdException)
        {
            // The badge keeps its last number.
        }
    }

    public void NoteCart(CartSnapshot cart) => Sections[(int)Tab.Cart].Badge = cart.Units;

    public void Open(Screen screen)
    {
        Current.Hide();
        Stack.Add(screen);
        Settle();
    }

    /// <summary>Closes the top screen. False when only the section is showing.</summary>
    public bool Back()
    {
        if (Stack.Count == 0) return false;
        var top = Stack[^1];
        Stack.RemoveAt(Stack.Count - 1);
        top.Close();
        Settle();
        return true;
    }

    /// <summary>Closes every screen and shows a section.</summary>
    public void ShowTab(Tab tab)
    {
        if (Stack.Count == 0)
        {
            if (tab == Tab) return;
            Current.Hide();
        }

        foreach (var screen in Stack) screen.Close();
        Stack.Clear();
        Tab = tab;
        Settle();
    }

    private void Settle()
    {
        Current = Stack.Count > 0 ? Stack[^1] : Root(Tab);
        foreach (var section in Sections) section.Selected = section.Tab == Tab;
        Changed();
        _ = ShowAsync(Current);
    }

    private static async Task ShowAsync(Screen screen)
    {
        try
        {
            await screen.ShowAsync();
        }
        catch (OperationCanceledException)
        {
            // It closed first.
        }
    }

    /// <summary>A section's own screen, kept as it was while the person is elsewhere.</summary>
    private Screen Root(Tab tab)
    {
        if (_roots.TryGetValue(tab, out var screen)) return screen;
        return _roots[tab] = tab switch
        {
            Tab.Shop => new StoreScreen(this),
            Tab.Cart => new CartScreen(this),
            Tab.Blog => new BlogScreen(this),
            Tab.Chat => new ChatScreen(this),
            Tab.Form => new FormScreen(this),
            Tab.Quiz => new QuizScreen(this),
            _ => new AccountScreen(this),
        };
    }
}
