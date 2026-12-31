using System.Text.Json;
using BusinessDash;
using BusinessDash.Forms;

namespace BdStarter.Tests;

/// <summary>A form in a blog post: drawn where the author put it, filled in like any other, and
/// sent with the post as its source.</summary>
public class PostFormTests
{
    private static string Marker(string slug) =>
        $"""<div class="bd-form-embed bd-form-id--3f0c bd-form--{slug}"><a href="https://acme.example/f/{slug}">Call me back</a></div>""";

    private static Server Post(string content, string access = "granted") => new Server()
        .On("GET blog/posts/spring-tips", JsonSerializer.Serialize(new
        {
            post = new { id = "1", slug = "spring-tips", title = "Spring tips", content },
            access,
        }))
        .On("GET forms/call-me", """{"id":"f1","slug":"call-me","name":"Call me back","fields":[{"id":"phone","type":"phone","label":"Your phone","required":true}]}""")
        .On("POST forms/call-me", """{"submissionId":"s1"}""", 201)
        .On("GET forms/gone", """{"code":"form_not_found","message":"Form not found."}""", 404)
        .On("GET forms/broken", """{"message":"Try again later."}""", 500);

    private static async Task<PostScreen> Open(Server server)
    {
        var post = new PostScreen(Make.App(server), "spring-tips");
        await post.ShowAsync();
        Assert.True(post.Ready);
        return post;
    }

    private static string Text(PostPiece piece) => string.Join(
        " | ",
        Assert.IsType<PostPiece.Text>(piece).Rows.Select(row => Assert.IsType<PostRow.One>(row).Block switch
        {
            PostBlock.Paragraph paragraph => paragraph.Text.PlainText(),
            PostBlock.Quote quote => quote.Text.PlainText(),
            var other => other.ToString(),
        }));

    [Fact]
    public async Task TheFormIsInThePostAndSendsThePostAsItsSource()
    {
        var server = Post($"<p>Before</p>{Marker("call-me")}<p>After</p>");
        var post = await Open(server);
        Assert.Equal(3, post.Pieces.Count);
        Assert.Equal("Before", Text(post.Pieces[0]));
        Assert.Equal("After", Text(post.Pieces[2]));
        var form = Assert.IsType<PostPiece.Form>(post.Pieces[1]);
        Assert.Equal(("call-me", "Call me back", "https://acme.example/f/call-me"), (form.Marker.Slug, form.Marker.Name, form.Marker.Url));
        // Loaded with the post, so it's drawn ready to fill in.
        Assert.Equal(BdLoadStatus.Ready, form.Controller.State.Status);
        Assert.Equal("Your phone", Assert.Single(form.Controller.Fields).Label);

        // Checked here first, as anywhere else.
        await form.Controller.SubmitAsync();
        Assert.Empty(server.To("POST forms/call-me"));
        form.Controller.SetValue("phone", "(555) 123-4567");
        Assert.IsType<BdSubmitSuccess>(await form.Controller.SubmitAsync());
        var sent = Make.Json(Assert.Single(server.To("POST forms/call-me")).Body);
        Assert.Equal(("blog:spring-tips", "(555) 123-4567"), (sent.GetProperty("source").GetString(), sent.GetProperty("data").GetProperty("phone").GetString()));
    }

    [Fact]
    public async Task SignedInTheFormIsFilledInAsTheCustomer()
    {
        var server = Post(Marker("call-me"));
        var app = Make.App(server);
        app.Account.Adopt(Make.Session());
        var post = new PostScreen(app, "spring-tips");
        await post.ShowAsync();
        Assert.IsType<PostPiece.Form>(Assert.Single(post.Pieces));
        Assert.Equal("tok-1", Assert.Single(server.To("GET forms/call-me")).Header("X-BD-Session-Token"));
    }

    [Fact]
    public async Task AFormBusinessDashNoLongerShowsLeavesTheTextWhole()
    {
        var post = await Open(Post($"<p>Before</p>{Marker("gone")}<p>After</p>"));
        Assert.Equal("Before | After", Text(Assert.Single(post.Pieces)));
    }

    [Fact]
    public async Task AFormThatCantBeReachedStillShowsAndTriesAgainItself()
    {
        var post = await Open(Post($"<p>Before</p>{Marker("broken")}"));
        var form = Assert.IsType<PostPiece.Form>(post.Pieces[1]);
        Assert.Equal(BdLoadStatus.Idle, form.Controller.State.Status);
        Assert.Equal("blog:spring-tips", form.Controller.SubmitOptions.Source);
    }

    [Fact]
    public async Task AMembersPostDrawsNoFormAndAsksForNone()
    {
        var server = Post($"<p>Here's how it starts.</p>{Marker("call-me")}", access: "paywall");
        var post = await Open(server);
        Assert.True(post.MembersOnly);
        Assert.Equal("Here's how it starts.", Text(Assert.Single(post.Pieces)));
        Assert.Empty(server.To("GET forms/call-me"));
    }

    [Fact]
    public async Task AFormInAQuoteStaysALink()
    {
        var server = Post($"<blockquote>{Marker("call-me")}</blockquote>");
        var post = await Open(server);
        var quote = Assert.IsType<PostBlock.Quote>(Assert.IsType<PostRow.One>(Assert.IsType<PostPiece.Text>(Assert.Single(post.Pieces)).Rows.Single()).Block);
        Assert.Equal("https://acme.example/f/call-me", Assert.Single(quote.Text).Link);
        Assert.Empty(server.To("GET forms/call-me"));
    }

    [Fact]
    public async Task TwoFormsInARowAreBothDrawn()
    {
        var post = await Open(Post($"{Marker("call-me")}\n{Marker("call-me")}"));
        Assert.Equal(2, post.Pieces.Count);
        Assert.All(post.Pieces, piece => Assert.IsType<PostPiece.Form>(piece));
        // Each is its own: what's typed in one isn't in the other.
        var (first, second) = ((PostPiece.Form)post.Pieces[0], (PostPiece.Form)post.Pieces[1]);
        Assert.NotSame(first.Controller, second.Controller);
    }
}

/// <summary>Which of a post's blocks sit beside a picture.</summary>
public class PostLayoutTests
{
    private static IReadOnlyList<PostRow> Rows(string html) => PostLayout.Rows(PostBlocks.From(html));

    private const string Picture = """<img src="https://img.example/a.jpg" alt="Oven" class="bd-img-half bd-img-left">""";

    [Fact]
    public void TextSmallerHeadingsAndListsSitBesideThePicture()
    {
        var rows = Rows(
            $"""<figure>{Picture}<figcaption>Our oven</figcaption></figure><p>One</p><h3>Small</h3><ul><li>A</li></ul><p>Two</p><h2>Next</h2><p>Three</p>""");
        Assert.Equal(3, rows.Count);
        var picture = Assert.IsType<PostRow.Picture>(rows[0]);
        Assert.Equal((BdWrappedImageSize.Half, BdWrappedImageSide.Left), (picture.Layout.Size, picture.Layout.Side));
        Assert.Equal("Our oven", picture.Caption!.Text.PlainText());
        Assert.Equal(
            [typeof(PostBlock.Paragraph), typeof(PostBlock.Heading), typeof(PostBlock.ItemList), typeof(PostBlock.Paragraph)],
            picture.Beside.Select(block => block.GetType()));
        // A section heading starts below it, and so does everything after.
        Assert.IsType<PostBlock.Heading>(Assert.IsType<PostRow.One>(rows[1]).Block);
        Assert.IsType<PostBlock.Paragraph>(Assert.IsType<PostRow.One>(rows[2]).Block);
    }

    [Theory]
    [InlineData("<blockquote>Q</blockquote>")]
    [InlineData("<pre>code</pre>")]
    [InlineData("<table><tr><td>1</td></tr></table>")]
    [InlineData("<hr>")]
    [InlineData("""<img src="https://img.example/b.jpg" class="bd-img-third bd-img-left">""")]
    public void AQuoteCodeATableALineOrAnotherPictureStartsBelowIt(string next)
    {
        var rows = Rows($"{Picture}{next}<p>After</p>");
        Assert.Empty(Assert.IsType<PostRow.Picture>(rows[0]).Beside);
        Assert.True(rows.Count >= 2);
    }

    [Theory]
    [InlineData("bd-img-full")]
    [InlineData("bd-img-half bd-img-center")]
    [InlineData("bd-img-third")]
    public void APictureOnALineOfItsOwnHasNothingBesideIt(string classes)
    {
        var rows = Rows($"""<img src="https://img.example/a.jpg" class="{classes}"><p>After</p>""");
        Assert.Empty(Assert.IsType<PostRow.Picture>(rows[0]).Beside);
        Assert.IsType<PostRow.One>(rows[1]);
    }

    [Fact]
    public void ALeftPictureAndTheRightOneAfterItShareARow()
    {
        var rows = Rows("""<img src="https://img.example/a.jpg" class="bd-img-quarter bd-img-left"><img src="https://img.example/b.jpg" class="bd-img-three-quarters bd-img-right"><p>After</p>""");
        Assert.Equal(2, rows.Count);
        var pair = Assert.IsType<PostRow.Pair>(rows[0]);
        Assert.Equal((BdWrappedImageSize.Quarter, BdWrappedImageSize.ThreeQuarters), (pair.Left.Layout.Size, pair.Right.Layout.Size));
        Assert.IsType<PostRow.One>(rows[1]);
    }

    [Fact]
    public void APictureFromBeforeTheChoiceIsARowLikeAnyOther()
    {
        var rows = Rows("""<img src="https://img.example/a.jpg" alt="Old"><p>After</p>""");
        Assert.Equal(new PostBlock.Image("https://img.example/a.jpg", "Old"), Assert.IsType<PostRow.One>(rows[0]).Block);
        Assert.IsType<PostRow.One>(rows[1]);
    }
}
