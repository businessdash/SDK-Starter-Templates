namespace BdStarter.Tests;

public class BlogTests
{
    [Fact]
    public async Task PinnedPostsLeadAndOlderOnesAreAdded()
    {
        var server = new Server()
            .On("GET blog/posts", sent => (200, sent.Query.Contains("cursor=2")
                ? """{"items":[{"id":"2","slug":"b","title":"B"},{"id":"3","slug":"c","title":"C"}],"nextCursor":null}"""
                : """{"items":[{"id":"1","slug":"a","title":"A","tags":["run"]},{"id":"2","slug":"b","title":"B","isPinned":true}],"nextCursor":2}"""))
            .On("GET blog/categories", """{"items":[{"id":"k1","name":"Training","description":"Plans"}]}""")
            .On("GET blog/tags", """{"items":["run"]}""");
        var blog = new BlogScreen(Make.App(server));
        await blog.ShowAsync();
        Assert.Equal(["B", "A"], blog.Posts!.Select(card => card.Post.Title));
        await blog.LoadOlderAsync();
        Assert.Equal(["B", "A", "C"], blog.Posts!.Select(card => card.Post.Title));
        Assert.False(blog.HasOlder);
        // A tag looks over the newest 50.
        blog.Tags!.Items[0].Selected = true;
        await Make.Until(() => blog.Posts is { Count: 1 });
        Assert.Contains("limit=50", server.To("GET blog/posts")[^1].Query);
        Assert.False(blog.HasOlder);
        blog.Categories!.Items[1].Selected = true;
        await Make.Until(() => blog.Posts is not null);
        Assert.Equal(("Training", "Plans"), (blog.Title, blog.About));
    }

    private static Server Post(string post, string access = "") => new Server()
        .On("GET blog/posts/plan", "{\"post\":" + post + access + "}")
        .On("GET blog/posts/plan/like", """{"liked":false,"likesCount":3}""")
        .On("POST blog/posts/plan/like", """{"liked":true,"likesCount":4}""")
        .On("GET blog/posts/plan/comments", """{"items":[{"id":"c1","content":"Nice","authorName":"Priya"}]}""");

    [Fact]
    public async Task SignedOutReadsAndIsSentToSignInToLike()
    {
        var server = Post("""{"id":"1","slug":"plan","title":"Plan","content":"<p>Hi</p>","ctaLabel":"Join","ctaHref":"javascript:alert(1)","tags":["a","b"]}""");
        var app = Make.App(server);
        var post = new PostScreen(app, "plan");
        await post.ShowAsync();
        Assert.Equal((1, 1, "3 likes", "Sign in to like"), (post.Pieces.Count, post.Comments.Count, post.LikesLabel, post.LikeLabel));
        Assert.Null(post.CtaLink);
        Assert.Equal("#a  #b", post.TagsLabel);
        await post.LikeAsync();
        Assert.Equal(Tab.Account, app.Tab);
        Assert.Empty(server.To("POST blog/posts/plan/like"));
    }

    [Fact]
    public async Task SignedInLikesAndCommentsWithTheirSession()
    {
        var server = Post("""{"id":"1","slug":"plan","title":"Plan"}""")
            .On("POST blog/posts/plan/comments", """{"comment":{"id":"c2"},"moderation":{"isApproved":false}}""");
        var app = Make.App(server);
        app.Account.Adopt(Make.Session());
        var post = new PostScreen(app, "plan");
        await post.ShowAsync();
        await post.LikeAsync();
        Assert.Equal(("4 likes", "Liked"), (post.LikesLabel, post.LikeLabel));
        post.Draft = "  ";
        Assert.False(post.CanPost);
        post.Draft = new string('x', 5001);
        await post.CommentAsync();
        Assert.Equal("Comments are up to 5,000 characters.", post.Problem);
        Assert.Empty(server.To("POST blog/posts/plan/comments"));
        post.Draft = " Thanks ";
        await post.CommentAsync();
        Assert.Equal(("Thanks! Your comment shows once it's approved.", "", null), (post.Sent, post.Draft, post.Problem));
        var sent = server.To("POST blog/posts/plan/comments")[0];
        Assert.Equal(("""{"content":"Thanks"}""", "tok-1"), (sent.Body, sent.Header("X-BD-Session-Token")));
    }

    [Fact]
    public async Task AMembersPostOpensAfterSigningIn()
    {
        var server = Post("""{"id":"1","slug":"plan","title":"Plan"}""", ",\"access\":\"paywall\"");
        var app = Make.App(server);
        var post = new PostScreen(app, "plan");
        await post.ShowAsync();
        Assert.True(post.OffersSignIn);
        app.Account.Adopt(Make.Session());
        server.On("GET blog/posts/plan", """{"post":{"id":"1","slug":"plan","title":"Plan","content":"<p>All of it</p>"}}""");
        await post.ShowAsync();
        Assert.Equal((false, 1), (post.MembersOnly, post.Pieces.Count));
    }

    [Fact]
    public void ALinkInAPostOpensOnlyWhenItsSafe()
    {
        var opened = new List<string>();
        var post = new PostScreen(Make.App(new Server(), opened: opened), "plan");
        post.OpenLink("https://example.com");
        post.OpenLink("file:///C:/x.exe");
        Assert.Equal(["https://example.com"], opened);
    }
}

public class ReviewTests
{
    private static Server Reviews() => new Server()
        .On("GET marketing/bundle", """{"reviews":{"rating":4.5,"totalCount":3,"counts":[{"rating":5,"count":2},{"rating":4,"count":1}]}}""")
        .On("GET reviews", sent => (200, sent.Query.Contains("offset=2")
            ? """{"items":[{"id":"r3","rating":4,"source":"google"}],"nextOffset":null,"totalCount":3}"""
            : """{"items":[{"id":"r1","rating":5,"source":"google","reviewUrl":"https://maps.google.com/r","reviewerName":"Priya"},{"id":"r2","rating":5,"source":"yelp","reviewUrl":"javascript:x"}],"nextOffset":2,"totalCount":3}"""))
        .On("POST customer-portal/reviews", """{"ok":true}""");

    [Fact]
    public async Task ReviewsShowTheirAverageAndPages()
    {
        var server = Reviews();
        var screen = new ReviewsScreen(Make.App(server));
        await screen.ShowAsync();
        Assert.Equal(("4.5", "3 reviews", 5), (screen.Average, screen.TotalLabel, screen.Bars.Count));
        Assert.Equal("5 stars: 2", screen.Bars[0].Spoken);
        Assert.Equal(["Read on Google", null], screen.Cards!.Select(card => card.LinkLabel));
        Assert.Equal(3, screen.Sources!.Items.Count);
        await screen.LoadMoreAsync();
        Assert.Equal((3, false), (screen.Cards!.Count, screen.HasMore));
        screen.Sources.Items[1].Selected = true;
        await Make.Until(() => screen.Cards is not null);
        Assert.Contains("source=google", server.To("GET reviews")[^1].Query);
    }

    [Fact]
    public async Task ReviewingTheBusinessNeedsStarsAndASession()
    {
        var server = Reviews();
        var app = Make.App(server);
        var writer = new ReviewWriter(app);
        Assert.Equal("Sign in to write a review", writer.OpenLabel);
        writer.OpenCommand.Execute(null);
        Assert.Equal((Tab.Account, false), (app.Tab, writer.IsOpen));
        app.Account.Adopt(Make.Session());
        writer.OpenCommand.Execute(null);
        Assert.True(writer.IsOpen);
        writer.Body = "Great work";
        await writer.SendAsync();
        Assert.Equal("Choose a rating from 1 to 5 stars.", writer.Problem);
        writer.Rating.Items[3].Selected = true;
        await writer.SendAsync();
        Assert.Equal((BusinessDash.Reviews.Sent, false, false), (writer.Sent, writer.IsOpen, writer.ShowsButton));
        Assert.Equal("""{"rating":4,"body":"Great work"}""", server.To("POST customer-portal/reviews")[0].Body);
    }

    [Fact]
    public async Task AJobsReviewStartsAtFiveStarsAndNamesTheJob()
    {
        var server = Reviews();
        var app = Make.App(server);
        app.Account.Adopt(Make.Session());
        var writer = new ReviewWriter(app, jobId: "j1") { Body = "Tidy" };
        await writer.SendAsync();
        Assert.Equal("""{"rating":5,"body":"Tidy","jobId":"j1"}""", server.To("POST customer-portal/reviews")[0].Body);
        Assert.Equal(BusinessDash.AccountText.ReviewSent, writer.Sent);
    }
}
