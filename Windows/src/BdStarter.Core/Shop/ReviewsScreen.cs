using BusinessDash;

namespace BdStarter;

/// <summary>A review of the business: who, when, where from, and what they said.</summary>
public sealed class ReviewCard(AppState app, Review review)
{
    public string Id { get; } = review.Id;
    public string Name { get; } = Reviews.ReviewerName(review);
    public string Initial { get; } = Reviews.ReviewerInitial(review);
    public string? Avatar { get; } = Reviews.SafeWebUrl(review.ReviewerImageUrl);
    public string Meta { get; } = Words.Joined(Reviews.Date(review.TimeCreated), Reviews.PlatformName(review.Source));
    public bool Verified { get; } = review.Verified == true;
    public StarsView Stars { get; } = new(review.Rating);
    public string? Text { get; } = review.Text?.Trim() is { Length: > 0 } text ? text : null;
    public IReadOnlyList<string> Photos { get; } = review.Photos.Select(Reviews.SafeWebUrl).OfType<string>().ToList();
    public string? LinkLabel { get; } =
        Reviews.Link(review) is null ? null : $"Read on {Reviews.PlatformName(review.Source)}";
    public Command Open { get; } = new(() => { if (Reviews.Link(review) is { } link) app.OpenLink(link); });
}

/// <summary>How many reviews gave this many stars.</summary>
public sealed record StarRow(StarBar Bar)
{
    public string Label => Words.Count(Bar.Stars, "star", "stars");
    public double Percent => Bar.Share * 100;
    public string Spoken => $"{Words.Count(Bar.Stars, "star", "stars")}: {Bar.Count}";
}

/// <summary>The business's reviews: the average and a bar per star, a platform filter, the
/// reviews with "Show more", and a review writer for the signed-in customer.</summary>
public sealed class ReviewsScreen : Screen
{
    private ReviewTotals? _totals;
    private string? _source;
    private int? _nextOffset;
    private int _total;
    private int _turn;
    private bool _started;
    private bool _failed;

    public ReviewsScreen(AppState app) : base(app)
    {
        Page = new PageItems(this);
        Writer = new ReviewWriter(app);
        MoreCommand = new Command(LoadMoreAsync);
        RetryCommand = new Command(LoadAsync);
    }

    public override string Title => "Reviews";
    public ReviewWriter Writer { get; }
    public Command MoreCommand { get; }
    public Command RetryCommand { get; }

    private ReviewSummary Summary => Reviews.Summarize(_totals, _total);
    public bool HasAverage => Summary.Average is not null;
    public string Average => Summary.Average is { } average ? Words.OneDecimal(average) : "";
    public StarsView AverageStars => new(Summary.Average ?? 0);
    public string TotalLabel => Words.Count(Summary.Total, "review", "reviews");
    public IReadOnlyList<StarRow> Bars { get; private set; } = [];

    public ChoiceGroup? Sources { get; private set; }
    public PageItems Page { get; }
    public IReadOnlyList<ReviewCard>? Cards
    {
        get;
        private set
        {
            field = value;
            Page.Show(value ?? []);
        }
    }

    public bool Loading => Cards is null && Notice is null;
    public bool LoadingMore { get; private set; }
    public bool HasMore => _nextOffset is not null && Cards is not null;
    public bool CanLoadMore => !LoadingMore;
    public string MoreLabel => LoadingMore ? "Loading…" : "Show more";
    public string? Notice => App.Client is null
        ? Words.NotConnected
        : _failed ? "Reviews aren't available right now. Please check back soon." : null;
    public bool CanRetry => _failed;
    public string? Empty => Cards is { Count: 0 } ? "No reviews yet" : null;

    public override async Task ShowAsync()
    {
        Writer.Refresh();
        if (App.Client is not { } client || _started) return;
        _started = true;
        var cards = LoadAsync();
        await Try(async () => _totals = await client.ReviewTotalsAsync(Closed));
        await cards;
        var bars = Summary.Histogram;
        if (bars.Any(bar => bar.Count > 0)) Bars = bars.Select(bar => new StarRow(bar)).ToList();
        Changed();
    }

    private async Task LoadAsync()
    {
        if (App.Client is not { } client) return;
        var turn = ++_turn;
        var source = _source;
        Cards = null;
        _failed = false;
        Changed();
        ReviewPage? page = null;
        var error = await Try(async () => page = await client.ReviewPageAsync(source: source, cancel: Closed));
        if (turn != _turn) return;
        _failed = error is not null;
        if (page is not null)
        {
            Cards = page.Items.Select(review => new ReviewCard(App, review)).ToList();
            _nextOffset = page.NextOffset;
            _total = page.TotalCount;
            // The platforms come from the unfiltered list, and stay put while one is picked.
            if (Sources is null && Reviews.SourcesIn(page.Items) is { Count: > 1 } sources)
            {
                Sources = new ChoiceGroup(
                    "Platform",
                    [new Choice(null, "All"), .. sources.Select(name => new Choice(name, Reviews.SourceLabel(name)))],
                    null,
                    name =>
                    {
                        _source = name;
                        _ = LoadAsync();
                    });
            }
        }

        Changed();
    }

    public async Task LoadMoreAsync()
    {
        if (App.Client is not { } client || Cards is not { } shown || _nextOffset is not { } offset || LoadingMore) return;
        var turn = _turn;
        LoadingMore = true;
        Changed();
        await Try(async () =>
        {
            var page = await client.ReviewPageAsync(offset: offset, source: _source, cancel: Closed);
            if (turn != _turn) return;
            var ids = shown.Select(card => card.Id).ToHashSet();
            Cards = [.. shown, .. page.Items.Where(item => !ids.Contains(item.Id)).Select(item => new ReviewCard(App, item))];
            _nextOffset = page.NextOffset;
        });
        LoadingMore = false;
        Changed();
    }
}

/// <summary>
/// Write a review: signed out, Sign in to write a review; signed in, the stars, a title
/// and the review. With a <c>jobId</c> it's about one of their jobs, and starts at 5 stars.
/// </summary>
public sealed class ReviewWriter : Observable
{
    private readonly AppState _app;
    private readonly string? _jobId;
    private bool _open;
    private string _title = "";
    private string _body = "";

    public ReviewWriter(AppState app, string? jobId = null)
    {
        _app = app;
        _jobId = jobId;
        Rating = new ChoiceGroup(
            "Your rating",
            Enumerable.Range(1, 5).Select(stars => new Choice(stars.ToString(), Words.Count(stars, "star", "stars"))),
            jobId is null ? null : "5",
            _ => { });
        OpenCommand = new Command(() =>
        {
            if (_app.Account.SignedIn) IsOpen = true;
            else _app.ShowTab(Tab.Account);
        });
        CancelCommand = new Command(() => { IsOpen = false; });
        SendCommand = new Command(SendAsync);
    }

    public Command OpenCommand { get; }
    public Command CancelCommand { get; }
    public Command SendCommand { get; }
    public ChoiceGroup Rating { get; }

    public bool IsOpen { get => _open; private set { if (Set(ref _open, value)) Changed(); } }
    public bool ShowsButton => !IsOpen && Sent is null;
    public string OpenLabel => !_app.Account.SignedIn
        ? "Sign in to write a review"
        : _jobId is null ? "Write a review" : "Leave a review";
    public int MaxTitle => Reviews.MaxTitleLength;
    public int MaxBody => Reviews.MaxLength;
    public string ReviewTitle { get => _title; set => Set(ref _title, value); }
    public string Body { get => _body; set { if (Set(ref _body, value)) Changed(); } }
    public string BodyLength => $"{Body.Length} / {MaxBody}";
    public bool Sending { get; private set; }
    public bool Idle => !Sending;
    public string SendLabel => Sending ? "Sending…" : "Send review";
    public string? Problem { get; private set; }

    /// <summary>What they read once it's sent.</summary>
    public string? Sent { get; private set; }

    /// <summary>Signed in or out since it was last on screen.</summary>
    public void Refresh() => Changed();

    public async Task SendAsync()
    {
        if (_app.Client is not { } client || _app.Account.Token is not { } token || Sending) return;
        var check = Reviews.Check(int.Parse(Rating.SelectedId ?? "0"), ReviewTitle, Body, _jobId);
        Problem = check.Error;
        if (check.Review is { } review)
        {
            Sending = true;
            Changed();
            try
            {
                await client.Portal(token).SubmitReviewAsync(review);
                Sent = _jobId is null ? Reviews.Sent : AccountText.ReviewSent;
                IsOpen = false;
            }
            catch (BdException error)
            {
                Problem = Words.Problem(error, "Couldn't send your review. Try again.");
            }

            Sending = false;
        }

        Changed();
    }
}
