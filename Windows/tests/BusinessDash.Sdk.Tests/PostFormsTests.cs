using System.Text.Json;

namespace BusinessDash.Sdk.Tests;

/// <summary>
/// Replays <c>post-forms-parity.json</c>: a post's safe HTML, and where the SDK's
/// <c>splitPostForms</c> cuts it. The Laravel, Phoenix, Vapor, Rust and Blood starters
/// replay the same file.
/// </summary>
public class PostFormsTests
{
    private static object Shape(PostPart part) => part switch
    {
        PostPart.Html html => new { kind = "html", html = html.Content },
        PostPart.Form form => new { kind = "form", slug = form.Slug, name = form.Name, url = form.Url },
        _ => throw new ArgumentOutOfRangeException(nameof(part)),
    };

    [Fact]
    public void CutsAPostWhereTheSdkDoes()
    {
        var file = Stub.Json(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "post-forms-parity.json")));
        var cases = file.GetProperty("cases").EnumerateArray().ToList();
        Assert.True(cases.Count >= 16);
        var misses = new List<string>();
        foreach (var each in cases)
        {
            var input = each.GetProperty("input").GetString()!;
            var want = each.GetProperty("parts").GetRawText();
            var got = JsonSerializer.Serialize(PostForms.Split(input).Select(Shape));
            if (JsonSerializer.Serialize(JsonDocument.Parse(want).RootElement) != got) misses.Add($"{input}\n    want {want}\n    got  {got}");
        }

        Assert.True(misses.Count == 0, string.Join("\n", misses));
    }

    [Fact]
    public void SafeHtmlIsTheSameMadeSafeAgain()
    {
        // The post is made safe before it's cut at its forms, and each piece again as it's read.
        var file = Stub.Json(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "post-html-parity.json")));
        Assert.All(file.GetProperty("cases").EnumerateArray(), each =>
        {
            var safe = PostHtml.Safe(each.GetProperty("input").GetString()!);
            Assert.Equal(safe, PostHtml.Safe(safe));
        });
    }

    [Fact]
    public void ABadEscapeIsNoSlug()
    {
        Assert.Equal("café", PostForms.PercentDecoded("caf%C3%A9"));
        Assert.Equal("☕ 😀", PostForms.PercentDecoded("%E2%98%95%20😀"));
        Assert.Null(PostForms.PercentDecoded("50%"));
        Assert.Null(PostForms.PercentDecoded("%ZZ"));
        Assert.Null(PostForms.PercentDecoded("%C3"));
        Assert.Null(PostForms.PercentDecoded("%C3é"));
        const string marker = """<div class="bd-form-embed bd-form--50%"><a href="https://x.test/f">Go</a></div>""";
        Assert.Equal([new PostPart.Html(marker)], PostForms.Split(marker));
    }

    [Fact]
    public void AMarkerWithAnIdAndNoSlugStaysALink()
    {
        const string marker = """<div class="bd-form-embed bd-form-id--3f0c"><a href="https://x.test/f">Go</a></div>""";
        Assert.Equal([new PostPart.Html(marker)], PostForms.Split(marker));
    }

    [Fact]
    public void TheCaseOfATagDoesntMatter()
    {
        var parts = PostForms.Split("""<P>a</P><DIV CLASS="bd-form-embed bd-form--x"><A HREF="HTTPS://x.test/f">Go</A></DIV>""");
        Assert.Equal(new PostPart.Form("x", "Go", "HTTPS://x.test/f"), parts[1]);
    }
}
