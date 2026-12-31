using BusinessDash;
using BusinessDash.SignIn;

namespace BdStarter;

/// <summary>A line in the cart.</summary>
public sealed class CartLine(CartItem item, string currency, bool enabled, Func<CartItem, int, Task> change)
{
    public string Name { get; } = item.Name ?? "Item";
    public string? Style { get; } = item.VariantTitle;
    public string? Image { get; } = item.ProductImage;
    public string Each { get; } = Money.Amount(item.UnitPrice, currency);
    public string Total { get; } = Money.Amount(item.Subtotal ?? (item.UnitPrice ?? 0) * item.Quantity, currency);
    public int Quantity { get; } = item.Quantity;
    public bool Enabled { get; } = enabled;
    public string FewerSpoken => Quantity <= 1 ? $"Remove {Name}" : $"One fewer {Name}";
    public string MoreSpoken => $"One more {Name}";
    public string RemoveSpoken => $"Remove {Name}";
    public string QuantitySpoken => $"Quantity {Quantity}";
    public Command Fewer { get; } = new(() => change(item, item.Quantity - 1));
    public Command More { get; } = new(() => change(item, item.Quantity + 1));
    public Command Remove { get; } = new(() => change(item, 0));
}

/// <summary>The cart: its lines, a coupon, the subtotal, and Checkout, which opens Stripe
/// in the browser. No card details touch this app.</summary>
public sealed class CartScreen : Screen
{
    private CartSnapshot? _cart;
    private BdException? _error;
    private string _code = "";

    public CartScreen(AppState app) : base(app)
    {
        RetryCommand = new Command(ShowAsync);
        ShopCommand = new Command(() => App.ShowTab(Tab.Shop));
        ApplyCouponCommand = new Command(ApplyCouponAsync);
        RemoveCouponCommand = new Command(() =>
            ChangeAsync(client => client.CartRemoveCouponAsync(App.VisitorToken, Closed)));
        ClearCommand = new Command(() => ChangeAsync(client => client.CartClearAsync(App.VisitorToken, Closed)));
        CheckoutCommand = new Command(CheckoutAsync);
    }

    public override string Title => "Cart";
    public Command RetryCommand { get; }
    public Command ShopCommand { get; }
    public Command ApplyCouponCommand { get; }
    public Command RemoveCouponCommand { get; }
    public Command ClearCommand { get; }
    public Command CheckoutCommand { get; }

    public IReadOnlyList<CartLine> Lines { get; private set; } = [];
    public bool Busy { get; private set; }
    public bool Idle => !Busy;

    /// <summary>What went wrong with the last change.</summary>
    public string? Note { get; private set; }
    public string? Notice => App.Client is null
        ? Words.NotConnected
        : _cart is null && _error is { } error ? Words.LoadProblem(error, "cart") : null;
    public bool CanRetry => App.Client is not null && Notice is not null;
    public bool Loading => Notice is null && _cart is null;
    public bool IsEmpty => _cart is { IsEmpty: true };
    public bool HasLines => _cart is { IsEmpty: false };
    public string Subtotal => Money.Amount(_cart?.Subtotal, _cart?.Currency ?? "USD");
    public string Code { get => _code; set => Set(ref _code, value); }
    public string? Coupon => _cart?.CouponCode is { Length: > 0 } code ? $"Coupon {code} applied" : null;
    public bool NoCoupon => Coupon is null;

    public override async Task ShowAsync()
    {
        if (App.Client is not { } client || Busy) return;
        _error = await Try(async () => Take(await client.CartAsync(App.VisitorToken, Closed)));
        Changed();
    }

    private void Take(CartSnapshot cart)
    {
        _cart = cart;
        App.NoteCart(cart);
        Arrange();
    }

    private void Arrange()
    {
        var currency = _cart?.Currency ?? "USD";
        Lines = (_cart?.Items ?? []).Select(item => new CartLine(item, currency, Idle, SetQuantityAsync)).ToList();
        Changed();
    }

    /// <summary>One change at a time. The cart BusinessDash answers with replaces the one shown.</summary>
    private async Task<bool> ChangeAsync(
        Func<BdClient, Task<CartSnapshot>> call, string failed = "Couldn't update your cart. Try again.")
    {
        if (App.Client is not { } client || Busy) return false;
        Busy = true;
        Note = null;
        Changed();
        var error = await Try(async () => _cart = await call(client));
        if (error is null) App.NoteCart(_cart!);
        else Note = Words.Problem(error, failed);
        Busy = false;
        Arrange();
        return error is null;
    }

    private Task SetQuantityAsync(CartItem item, int quantity) => ChangeAsync(client => quantity < 1
        ? client.CartRemoveAsync(App.VisitorToken, item.Id, Closed)
        : client.CartSetQuantityAsync(App.VisitorToken, item.Id, quantity, Closed));

    public async Task ApplyCouponAsync()
    {
        var code = Code.Trim();
        if (code.Length == 0) return;
        if (await ChangeAsync(
            client => client.CartApplyCouponAsync(App.VisitorToken, code, Closed), "That code didn't work."))
        {
            Code = "";
        }
    }

    /// <summary>
    /// Opens Stripe in the browser and the order's own screen here. Stripe sends the
    /// browser back to an address on this computer, which only has to be there: the order
    /// screen also asks BusinessDash whether it's paid.
    /// </summary>
    public async Task CheckoutAsync()
    {
        if (App.Client is not { } client || Busy) return;
        Busy = true;
        Note = null;
        Changed();
        var back = new BdLoopback("You can close this tab and go back to the app.");
        CheckoutSession? session = null;
        try
        {
            var error = await Try(async () => session = await client.StartCheckoutAsync(
                App.VisitorToken, back.Url + "/success", back.Url + "/cancel", Closed));
            if (error is not null) Note = Words.Problem(error, "Couldn't start checkout. Try again.");
            else if (!App.OpenLink(session!.StripeUrl))
            {
                session = null;
                Note = "Couldn't open your browser. Try again.";
            }
        }
        finally
        {
            Busy = false;
            Changed();
        }

        if (session is null) back.Dispose();
        else App.Open(new OrderScreen(App, session, back));
    }
}

/// <summary>While the customer pays in the browser, and then whether it went through.</summary>
public sealed class OrderScreen : Screen
{
    private enum Stage { Paying, Paid, Unconfirmed }

    private readonly CheckoutSession _session;
    private readonly BdLoopback _back;
    private readonly TimeSpan _poll;
    private Stage _stage;
    private string? _email;
    private bool _watching;

    /// <param name="poll">How often to ask whether it's paid.</param>
    public OrderScreen(AppState app, CheckoutSession session, BdLoopback back, TimeSpan? poll = null) : base(app)
    {
        _session = session;
        _back = back;
        _poll = poll ?? TimeSpan.FromSeconds(4);
        OpenAgainCommand = new Command(() => { App.OpenLink(_session.StripeUrl); });
        ShopCommand = new Command(() => App.ShowTab(Tab.Shop));
    }

    public override string Title => "Order";
    public Command OpenAgainCommand { get; }
    public Command ShopCommand { get; }
    public bool Paying => _stage == Stage.Paying;
    public bool Done => !Paying;
    public string Heading => _stage switch
    {
        Stage.Paying => "Finish paying in your browser",
        Stage.Paid => "Thank you for your order",
        _ => "Your order",
    };

    public string Detail => _stage switch
    {
        Stage.Paying => "This page changes when your payment goes through.",
        Stage.Paid when _email is { Length: > 0 } => $"Your payment went through. A receipt is on its way to {_email}.",
        Stage.Paid => "Your payment went through.",
        _ => "We're confirming your payment. You'll get an email when it's done.",
    };

    /// <summary>Waits for the browser to come back, asking BusinessDash meanwhile: the
    /// customer may pay and close the tab.</summary>
    public override async Task ShowAsync()
    {
        if (App.Client is not { } client || _watching) return;
        _watching = true;
        var back = _back.WaitAsync(Closed);
        // A checkout can be paid for an hour.
        var until = DateTimeOffset.UtcNow.AddMinutes(65);
        var asksLeft = int.MaxValue;
        while (DateTimeOffset.UtcNow < until && asksLeft-- > 0)
        {
            if (asksLeft > 5) await Task.WhenAny(back, Task.Delay(_poll, Closed));
            else await Task.Delay(_poll, Closed);
            Closed.ThrowIfCancellationRequested();
            var id = _session.SessionId;
            if (back.IsCompletedSuccessfully)
            {
                if (back.Result.Path == "/cancel")
                {
                    App.ShowTab(Tab.Cart);
                    return;
                }

                id ??= back.Result["session_id"];
                // They're back, so the answer is only a moment away.
                if (asksLeft > 5) asksLeft = 5;
            }

            if (id is null) continue;
            CheckoutStatus? status = null;
            await Try(async () => status = await client.CheckoutStatusAsync(id, Closed));
            if (status is not { IsPaid: true }) continue;
            _email = status.CustomerEmail;
            _stage = Stage.Paid;
            Changed();
            // BusinessDash empties a paid cart: the badge follows.
            await App.RefreshCartAsync();
            return;
        }

        _stage = Stage.Unconfirmed;
        Changed();
    }

    public override void Close()
    {
        base.Close();
        _back.Dispose();
    }
}
