using BusinessDash;
using BusinessDash.Forms;

namespace BdStarter;

/// <summary>A post in the list.</summary>
public sealed class PostCard(AppState app, BlogPost post)
{
    public BlogPost Post { get; } = post;
    public string Meta { get; } = Words.Joined(
        PostHtml.Date(post.PublishedAt), $"{PostHtml.ReadingMinutes(post.Content)} min read");
    public string Spoken => Words.Joined(Post.IsPinned ? "Pinned" : null, Post.Title, Meta);
    public Command Open { get; } = new(() => app.Open(new PostScreen(app, post.Slug)));
}

/// <summary>The blog: categories, tags, pinned posts first, and "Older posts". A tag is
/// matched over the newest 50 posts, as the API filters by category only.</summary>
public sealed class BlogScreen : Screen
{
    private const int PageSize = 12;

    private IReadOnlyList<BlogCategory> _categories = [];
    private string? _categoryId;
    private string? _tag;
    private int? _cursor;
    private int _turn;
    private bool _started;
    private bool _failed;

    public BlogScreen(AppState app) : base(app)
    {
        Page = new PageItems(this);
        OlderCommand = new Command(LoadOlderAsync);
        RetryCommand = new Command(LoadAsync);
    }

    public Command OlderCommand { get; }
    public Command RetryCommand { get; }
    private BlogCategory? Category => _categories.FirstOrDefault(category => category.Id == _categoryId);
    public override string Title => Category?.Name ?? "Blog";
    public string? About => Category?.Description;
    public ChoiceGroup? Categories { get; private set; }
    public ChoiceGroup? Tags { get; private set; }
    public PageItems Page { get; }
    public IReadOnlyList<PostCard>? Posts
    {
        get;
        private set
        {
            field = value;
            Page.Show(value ?? []);
        }
    }

    public bool Loading => Posts is null && Notice is null;
    public bool LoadingMore { get; private set; }
    public bool HasOlder => _cursor is not null && Posts is not null;
    public bool CanLoadOlder => !LoadingMore;
    public string OlderLabel => LoadingMore ? "Loading…" : "Older posts";
    public string? Notice => App.Client is null
        ? Words.NotConnected
        : _failed ? "The blog isn't available right now. Please check back soon." : null;
    public bool CanRetry => _failed;
    public string? Empty => Posts is { Count: 0 }
        ? _categoryId is null && _tag is null ? "No posts here yet" : "No posts here yet. Try another topic."
        : null;

    public override async Task ShowAsync()
    {
        if (App.Client is not { } client || _started) return;
        _started = true;
        var posts = LoadAsync();
        await Try(async () =>
        {
            _categories = await client.BlogCategoriesAsync(Closed);
            if (_categories.Count == 0) return;
            Categories = new ChoiceGroup(
                "Category",
                [new Choice(null, "All"), .. _categories.Select(category => new Choice(category.Id, category.Name))],
                null,
                id =>
                {
                    _categoryId = id;
                    _ = LoadAsync();
                });
        });
        await Try(async () =>
        {
            var tags = await client.BlogTagsAsync(Closed);
            if (tags.Count == 0) return;
            Tags = new ChoiceGroup(
                "Tag",
                tags.Select(tag => new Choice(tag, $"#{tag}")),
                null,
                tag =>
                {
                    _tag = tag;
                    _ = LoadAsync();
                },
                clearable: true);
        });
        Changed();
        await posts;
    }

    private async Task LoadAsync()
    {
        if (App.Client is not { } client) return;
        var turn = ++_turn;
        var tag = _tag;
        Posts = null;
        _failed = false;
        Changed();
        BlogPage? page = null;
        var error = await Try(async () =>
            page = await client.BlogPageAsync(tag is null ? PageSize : 50, categoryId: _categoryId, cancel: Closed));
        // A topic picked since then is loading its own.
        if (turn != _turn) return;
        _failed = error is not null;
        if (page is not null)
        {
            // Pinned first. The rest keep their order.
            Posts = page.Items.Where(post => tag is null || post.Tags.Contains(tag))
                .OrderByDescending(post => post.IsPinned).Select(post => new PostCard(App, post)).ToList();
            _cursor = tag is null ? page.NextCursor : null;
        }

        Changed();
    }

    public async Task LoadOlderAsync()
    {
        if (App.Client is not { } client || Posts is not { } shown || _cursor is not { } from || LoadingMore) return;
        var turn = _turn;
        LoadingMore = true;
        Changed();
        // When it fails the button stays, and trying again is the answer.
        await Try(async () =>
        {
            var page = await client.BlogPageAsync(PageSize, from, _categoryId, Closed);
            if (turn != _turn) return;
            var ids = shown.Select(card => card.Post.Id).ToHashSet();
            Posts = [.. shown, .. page.Items.Where(post => !ids.Contains(post.Id)).Select(post => new PostCard(App, post))];
            _cursor = page.NextCursor;
        });
        LoadingMore = false;
        Changed();
    }
}

/// <summary>A comment on a post.</summary>
public sealed class CommentRow(BlogComment comment)
{
    public string Byline { get; } = Words.Joined(
        comment.AuthorName is { Length: > 0 } name ? name : "Reader", PostHtml.Date(comment.CreatedAt));
    public string Content { get; } = comment.Content;
}

/// <summary>A post, with likes and comments for the signed-in customer.</summary>
public sealed class PostScreen : Screen
{
    /// <summary>The longest comment BusinessDash takes.</summary>
    public const int CommentMax = 5000;

    private readonly string _slug;
    private BdException? _error;
    private PostLikes? _likes;
    private string _draft = "";
    private string? _loadedFor;
    private bool _loaded;

    public PostScreen(AppState app, string slug) : base(app)
    {
        _slug = slug;
        LikeCommand = new Command(LikeAsync);
        CommentCommand = new Command(CommentAsync);
        SignInCommand = new Command(() => App.ShowTab(Tab.Account));
        CtaCommand = new Command(() => { if (CtaLink is { } link) App.OpenLink(link); });
    }

    public Command LikeCommand { get; }
    public Command CommentCommand { get; }
    public Command SignInCommand { get; }
    public Command CtaCommand { get; }

    public BlogPostDetail? Detail { get; private set; }
    public BlogPost? Post => Detail?.Post;
    // The post's own title is in the post, at full length.
    public override string Title => "Blog";
    /// <summary>The post's text and its forms, in order. A members' post has no forms.</summary>
    public IReadOnlyList<PostPiece> Pieces { get; private set; } = [];
    public bool Ready => Detail is not null;
    public bool Loading => !Ready && Notice is null;
    public string? Notice => App.Client is null
        ? Words.NotConnected
        : !Ready && _error is { } error
            ? error is BdHttpException { Status: 404 }
                ? "This post is gone."
                : "The blog isn't available right now. Please check back soon."
            : null;

    public string Meta => Post is { } post
        ? Words.Joined(
            post.AuthorName, PostHtml.Date(post.PublishedAt), $"{PostHtml.ReadingMinutes(post.Content)} min read")
        : "";

    /// <summary>For members, and this customer isn't one yet.</summary>
    public bool MembersOnly => Detail?.IsPaywalled == true;
    public bool OffersSignIn => MembersOnly && !SignedIn;
    public string TagsLabel => string.Join("  ", (Post?.Tags ?? []).Select(tag => $"#{tag}"));

    public string? CtaLink => Post is { CtaLabel.Length: > 0 } post ? Links.Safe(post.CtaHref?.Trim()) : null;

    public bool SignedIn => App.Account.SignedIn;
    public bool Liking { get; private set; }
    public bool CanLike => !Liking;
    public bool Liked => _likes?.Liked == true;
    public string LikeLabel => !SignedIn ? "Sign in to like" : Liked ? "Liked" : "Like";
    public string LikesLabel => Words.Count(_likes?.Count ?? Post?.Likes ?? 0, "like", "likes");

    public IReadOnlyList<CommentRow> Comments { get; private set; } = [];
    public string CommentsLabel => Comments.Count > 0 ? $"Comments ({Comments.Count})" : "Comments";
    public string Draft { get => _draft; set { if (Set(ref _draft, value)) Changed(); } }
    public string DraftLength => $"{Draft.Length} / {CommentMax}";
    public bool Posting { get; private set; }
    public bool CanPost => !Posting && Draft.Trim().Length > 0;
    public string PostLabel => Posting ? "Posting…" : "Post comment";
    public string? Sent { get; private set; }
    public string? Problem { get; private set; }

    /// <summary>Signing in or out loads it again: signed in, a members' post comes with its
    /// body, and the likes say whether this customer liked it.</summary>
    public override async Task ShowAsync()
    {
        var token = App.Account.Token;
        if (App.Client is not { } client || (_loaded && _loadedFor == token)) return;
        _loadedFor = token;
        var likes = Try(async () => _likes = await client.PostLikesAsync(_slug, token, Closed));
        _error = await Try(async () =>
        {
            var detail = await client.BlogPostAsync(_slug, token, Closed);
            Pieces = await PiecesAsync(client, detail, token);
            Detail = detail;
            _loaded = true;
        });
        Changed();
        await likes;
        await LoadCommentsAsync(client);
        Changed();
    }

    /// <summary>How long a form in the post may take to answer before the post shows without it loaded.</summary>
    private static readonly TimeSpan FormWait = TimeSpan.FromSeconds(8);

    /// <summary>
    /// The post cut at its forms, each form asked for at once. A form BusinessDash no
    /// longer shows is left out, and the text either side of it reads on as one. A
    /// members' post shows no forms.
    /// </summary>
    private async Task<IReadOnlyList<PostPiece>> PiecesAsync(BdClient client, BlogPostDetail detail, string? token)
    {
        // A long post takes a moment to read: not on the thread that draws.
        var parts = await Task.Run(() => PostForms.Split(PostHtml.Safe(detail.Post.Content ?? "")), Closed);
        var post = detail.Post.Slug is { Length: > 0 } slug ? slug : _slug;
        var forms = detail.IsPaywalled
            ? []
            : await Task.WhenAll(parts.OfType<PostPart.Form>().Select(form => FormAsync(client, form, post, token)));
        return await Task.Run(() => Assemble(parts, forms), Closed);
    }

    private static List<PostPiece> Assemble(IReadOnlyList<PostPart> parts, IReadOnlyList<PostPiece.Form?> forms)
    {
        var pieces = new List<PostPiece>();
        var text = "";
        var next = 0;
        foreach (var part in parts)
        {
            if (part is PostPart.Html html)
            {
                text += html.Content;
                continue;
            }

            if (next >= forms.Count || forms[next++] is not { } form) continue;
            Flush();
            pieces.Add(form);
        }

        Flush();
        return pieces;

        void Flush()
        {
            var blocks = PostBlocks.From(text);
            text = "";
            if (blocks.Count > 0) pieces.Add(new PostPiece.Text(PostLayout.Rows(blocks)));
        }
    }

    /// <summary>A form for the post, already loaded. Null when it's off or deleted.</summary>
    private async Task<PostPiece.Form?> FormAsync(BdClient client, PostPart.Form marker, string post, string? token)
    {
        var backend = new BdPackageFormsBackend(client, token);
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(Closed);
        wait.CancelAfter(FormWait);
        BdFormController form;
        try
        {
            form = new BdFormController(await backend.SchemaAsync(marker.Slug, wait.Token), backend, Closed);
        }
        catch (BdFormsException gone) when (gone.Status == 404)
        {
            return null;
        }
        catch (Exception error) when (error is not OperationCanceledException || !Closed.IsCancellationRequested)
        {
            // No answer yet: the form loads itself, and offers to try again.
            form = new BdFormController(marker.Slug, backend, Closed);
        }

        form.SubmitOptions = new BdSubmitOptions(Source: $"blog:{post}");
        return new PostPiece.Form(marker, form);
    }

    /// <summary>The comments already shown stay if this fails.</summary>
    private Task LoadCommentsAsync(BdClient client) => Try(async () =>
        Comments = (await client.PostCommentsAsync(_slug, cancel: Closed)).Select(c => new CommentRow(c)).ToList());

    public async Task LikeAsync()
    {
        if (App.Account.Token is not { } token)
        {
            App.ShowTab(Tab.Account);
            return;
        }

        if (App.Client is not { } client || Liking) return;
        Liking = true;
        Changed();
        await Try(async () => _likes = await client.TogglePostLikeAsync(_slug, token, Closed));
        Liking = false;
        Changed();
    }

    public async Task CommentAsync()
    {
        if (App.Client is not { } client || App.Account.Token is not { } token || !CanPost) return;
        var content = Draft.Trim();
        Sent = Problem = null;
        if (content.Length > CommentMax)
        {
            Problem = "Comments are up to 5,000 characters.";
            Changed();
            return;
        }

        Posting = true;
        Changed();
        var error = await Try(async () =>
        {
            var posted = await client.PostCommentAsync(_slug, content, token, Closed);
            Draft = "";
            Sent = posted.IsApproved ? "Comment posted." : "Thanks! Your comment shows once it's approved.";
        });
        if (error is null) await LoadCommentsAsync(client);
        else Problem = "Couldn't post your comment. Try again.";
        Posting = false;
        Changed();
    }

    /// <summary>Opens a web, mail or phone address from the post. Anything else does nothing.</summary>
    public void OpenLink(string link)
    {
        if (Links.Safe(link) is { } safe) App.OpenLink(safe);
    }
}
