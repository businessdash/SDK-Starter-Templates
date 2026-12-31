using System.Text.Json;

namespace BusinessDash.Sdk.Tests;

public class PostHtmlTests
{
    /// <summary>Every BusinessDash starter checks its port against the same cases.</summary>
    [Fact]
    public void CleansTheSameAsEveryOtherStarter()
    {
        var file = Stub.Json(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "post-html-parity.json")));
        var cases = file.GetProperty("cases").EnumerateArray().ToList();
        Assert.True(cases.Count >= 20);
        Assert.All(cases, each => Assert.Equal(
            each.GetProperty("output").GetString(), PostHtml.Safe(each.GetProperty("input").GetString()!)));
    }

    [Fact]
    public void ALongUnclosedTagIsText() =>
        Assert.StartsWith("&lt;a ", PostHtml.Safe("<a " + string.Concat(Enumerable.Repeat("\"x\" ", 50_000))));

    [Fact]
    public void ReadsAsBlocksWithScriptsAndUnsafeLinksGone()
    {
        var blocks = PostBlocks.From(
            """
            <h2>Weeks 1 to 3</h2><p>Run <strong>easy</strong> &amp; <a href="https://example.com/x">read this</a>
            <a href="javascript:alert(1)">bad</a> <a href="/store">ours</a></p>
            <script>alert(1)</script>
            <ul><li>Monday<ul><li>20 min</li></ul>then rest</li><li>Friday</li></ul>
            <ol start="3"><li>Third</li></ol>
            <img src="https://img.example/a.jpg" alt="Shoe"><img src="/local.jpg">
            <blockquote>Easy means talking.</blockquote><pre>let x = 1</pre><hr>
            """);
        Assert.Equal(8, blocks.Count);
        var heading = Assert.IsType<PostBlock.Heading>(blocks[0]);
        Assert.Equal((2, "Weeks 1 to 3"), (heading.Level, heading.Text.PlainText()));
        var body = Assert.IsType<PostBlock.Paragraph>(blocks[1]).Text;
        Assert.Equal("Run easy & read this bad ours", body.PlainText());
        Assert.Equal(["https://example.com/x"], body.Select(run => run.Link).OfType<string>());
        Assert.Contains(body, run => run is { Bold: true, Text: "easy" });
        var list = Assert.IsType<PostBlock.ItemList>(blocks[2]).Items;
        Assert.Equal(["•", "◦", "", "•"], list.Select(item => item.Marker));
        Assert.Equal(["Monday", "20 min", "then rest", "Friday"], list.Select(item => item.Text.PlainText()));
        Assert.Equal([0, 1, 0, 0], list.Select(item => item.Depth));
        Assert.Equal("3.", Assert.IsType<PostBlock.ItemList>(blocks[3]).Items[0].Marker);
        Assert.Equal(new PostBlock.Image("https://img.example/a.jpg", "Shoe"), blocks[4]);
        Assert.IsType<PostBlock.Quote>(blocks[5]);
        Assert.Equal(new PostBlock.Code("let x = 1"), blocks[6]);
        Assert.Equal(new PostBlock.Rule(), blocks[7]);
    }

    [Fact]
    public void KeepsTablesCaptionsPhoneAndMailLinks()
    {
        var blocks = PostBlocks.From(
            "<figure><img src=\"https://img.example/b.jpg\" alt=\"\"><figcaption>Our <em>shop</em></figcaption></figure>"
            + "<table><thead><tr><th>Size</th><th>Drop</th></tr></thead><tbody><tr><td>S</td><td>8 mm</td></tr></tbody></table>"
            + "<p><a href=\"tel:+15551234567\">Call</a> or <a href=\"mailto:hi@example.com\">write</a></p>");
        Assert.Equal(
            [typeof(PostBlock.Image), typeof(PostBlock.Caption), typeof(PostBlock.Table), typeof(PostBlock.Paragraph)],
            blocks.Select(block => block.GetType()));
        var rows = ((PostBlock.Table)blocks[2]).Rows;
        Assert.Equal([true, false], rows.Select(row => row.IsHeader));
        Assert.Equal(["Size,Drop", "S,8 mm"], rows.Select(row => string.Join(',', row.Cells.Select(cell => cell.PlainText()))));
        Assert.Equal(
            ["tel:+15551234567", "mailto:hi@example.com"],
            ((PostBlock.Paragraph)blocks[3]).Text.Select(run => run.Link).OfType<string>());
    }

    [Fact]
    public void TimesAndDatesAPost()
    {
        Assert.Equal(3, PostHtml.ReadingMinutes("<p>" + string.Concat(Enumerable.Repeat("word ", 700)) + "</p>"));
        Assert.Equal(1, PostHtml.ReadingMinutes(null));
        Assert.Equal("November 18, 2026", PostHtml.Date("2026-11-18T15:00:00.000Z"));
        Assert.Equal("November 19, 2026", PostHtml.Date("2026-11-18T22:00:00-05:00"));
        Assert.Equal("November 18, 2026", PostHtml.Date("2026-11-18"));
        Assert.All(new[] { "not a date", "12:30", "", null, "2026-13-40" }, each => Assert.Equal("", PostHtml.Date(each)));
    }
}

public class ProductPageTests
{
    private static readonly Dictionary<string, string> Nothing = [];

    private static readonly ProductView Shoe = ProductView.From(Stub.Json(
        """
        {"id":"p1","name":"Trainer","category":{"name":"Shoes"},
         "productImages":[{"url":"b.jpg","order":2},{"url":"a.jpg","order":1}],
         "variants":[{"id":"v1","name":"Blue","price":120,"stock":0},{"id":"v2","name":"Black","price":120}],
         "variantImages":[{"variantId":"v2","url":"black.jpg","order":1}],
         "crossVariantTitles":[{"id":"t1","title":"Size","variantId":null}],
         "crossVariants":[
           {"id":"o3","crossVariantTitleId":"t1","value":"L","price":125,"stock":3},
           {"id":"o1","crossVariantTitleId":"t1","value":"S","price":120},
           {"id":"o2","crossVariantTitleId":"t1","value":"M","price":120,"isLive":false}],
         "specifications":{"features":["Light"],"groups":[{"name":"Fit","rows":[{"label":"Drop","value":"8 mm"},{"label":"","value":"x"}]}]}}
        """));

    private static Dictionary<string, string> Size(string id) => new() { ["t1"] = id };

    [Fact]
    public void OpensOnTheFirstStyleThatCanBeBought()
    {
        Assert.Equal("v2", Shoe.DefaultVariant?.Id);
        Assert.Equal(["black.jpg"], Shoe.Gallery("v2"));
        Assert.Equal(["a.jpg", "b.jpg"], Shoe.Gallery("v1"));
        Assert.Equal("Shoes", Shoe.CategoryName);
        Assert.Equal(["Light"], Shoe.Features);
        Assert.Equal(new SpecRow("Drop", "8 mm"), Assert.Single(Assert.Single(Shoe.Specs).Rows));
    }

    [Fact]
    public void SizesGoSmallestFirstAndThePriceIsFromUntilAllAreChosen()
    {
        Assert.Equal(["S", "M", "L"], Shoe.OptionGroups("v2")[0].Values.Select(value => value.Value));
        Assert.Equal(new ProductPrice(120, From: true, Ready: false), Shoe.Price("v2", Nothing));
        Assert.Equal(new ProductPrice(125, From: false, Ready: true, Stock: 3), Shoe.Price("v2", Size("o3")));
        Assert.Equal("L", Shoe.ChosenOptions("v2", Size("o3"))?["Size"]);
        Assert.Null(Shoe.ChosenOptions("v2", Nothing));
        Assert.False(Shoe.Price("v2", Size("o2")).Ready);
        Assert.Null(Shoe.Price("v1", Nothing).Amount);
    }

    private const string Release =
        """
        {"name":"Founder's Edition","currency":"usd","label":"First 500 founders","priceCents":2999,"remaining":500,
         "tiers":[{"label":"First 500 founders","priceCents":2999,"quantity":500,"remaining":500,"state":"open"},
                  {"label":"Final founder release","priceCents":3999,"quantity":null,"remaining":null,"state":"upcoming"}]}
        """;

    private static ProductView Priced(string? release, bool sizes = true) => ProductView.From(Stub.Json(
        """{"id":"p1","variants":[{"id":"v1","price":40,"stock":7},{"id":"v2","price":40,"stock":0}],"crossVariantTitles":["""
        + (sizes ? """{"id":"t1","title":"Size","variantId":null}""" : "")
        + """],"crossVariants":[{"id":"o1","crossVariantTitleId":"t1","value":"S","price":40},{"id":"o2","crossVariantTitleId":"t1","value":"L","price":45,"stock":3},{"id":"o3","crossVariantTitleId":"t1","value":"M","price":40,"isLive":false}]"""
        + (release is null ? "" : ",\"priceRelease\":" + release) + "}"));

    [Fact]
    public void ARunningPriceReleaseReadsWithItsWholeLadder()
    {
        var read = Priced(Release).PriceRelease!;
        Assert.Equal(("Founder's Edition", "usd", 2999, 29.99, 500), (read.Name, read.Currency, read.PriceCents, read.Price, read.Remaining));
        Assert.Equal(
            [
                new PriceReleaseTier("First 500 founders", 2999, 500, 500, PriceReleaseTierState.Open),
                new PriceReleaseTier("Final founder release", 3999, null, null, PriceReleaseTierState.Upcoming),
            ],
            read.Tiers);
        var odd = Priced("""{"priceCents":2999,"tiers":[{"label":"A","priceCents":2999,"state":"paused"},{"label":"B"},"odd"]}""").PriceRelease!;
        Assert.Equal([new PriceReleaseTier("A", 2999, null, null, PriceReleaseTierState.Unknown)], odd.Tiers);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("null")]
    [InlineData("""{"name":"Launch"}""")]
    [InlineData("""{"priceCents":"2999"}""")]
    [InlineData("\"soon\"")]
    [InlineData("[]")]
    public void AMissingOrOddPriceReleaseReadsAsNone(string? release) => Assert.Null(Priced(release).PriceRelease);

    [Fact]
    public void ThePriceIsTheReleasesWhileOneRuns()
    {
        var running = Priced(Release);
        Assert.Equal(new ProductPrice(29.99, From: false, Ready: false), running.Price("v1", Nothing));
        Assert.Equal(new ProductPrice(29.99, From: false, Ready: true, Stock: 3), running.Price("v1", Size("o2")));
        Assert.Equal(new ProductPrice(29.99, From: false, Ready: true, Stock: 7), Priced(Release, sizes: false).Price("v1", Nothing));
        Assert.Null(running.Price("v1", Size("o3")).Amount);
        Assert.Null(running.Price("v2", Nothing).Amount);
        Assert.Equal(new ProductPrice(40, From: true, Ready: false), Priced(null).Price("v1", Nothing));
        Assert.Equal(new ProductPrice(45, From: false, Ready: true, Stock: 3), Priced(null).Price("v1", Size("o2")));
    }
}

public class UnlockTests
{
    private static readonly JsonElement Catalog = Stub.Json(
        """
        {"unlocks":[{"name":"plus","products":[{"id":"plus-product"},{"id":"bundle"}]},
                    {"name":"games","products":[{"id":"games-product"},{"id":"bundle"}]}]}
        """);

    private static JsonElement Customer(string unlocked) => Stub.Json("{\"unlocks\":[\"games\",\"plus\"]" + unlocked + "}");

    [Theory]
    [InlineData("plus-product", ",\"unlocked\":[\"plus\"]", true)]
    [InlineData("games-product", ",\"unlocked\":[\"plus\"]", false)]
    [InlineData("bundle", ",\"unlocked\":[\"plus\"]", false)]
    [InlineData("bundle", ",\"unlocked\":[\"games\",\"plus\"]", true)]
    [InlineData("shirt", ",\"unlocked\":[\"games\",\"plus\"]", false)]
    [InlineData("plus-product", "", false)]
    public void AProductIsUnlockedOnlyWhenEverythingItOpensIs(string product, string unlocked, bool expected) =>
        Assert.Equal(expected, Unlocks.AlreadyUnlocked(product, Catalog, Customer(unlocked)));

    [Fact]
    public void OddAnswersUnlockNothing()
    {
        Assert.Equal(["plus"], Unlocks.Unlocked(Customer(",\"unlocked\":[\"plus\",7,null,\"\"]")));
        Assert.Empty(Unlocks.Unlocked(null));
        Assert.Empty(Unlocks.Unlocked(Stub.Json("[]")));
        Assert.False(Unlocks.AlreadyUnlocked("plus-product", Stub.Json("""{"unlocks":"odd"}"""), Customer(",\"unlocked\":[\"plus\"]")));
        Assert.False(Unlocks.AlreadyUnlocked("plus-product", null, Customer(",\"unlocked\":[\"plus\"]")));
    }
}

public class ReviewRuleTests
{
    private static Review From(string source, string url) => new() { Id = "r", Rating = 5, Source = source, ReviewUrl = url };

    [Fact]
    public void SummarizesFromTheBundlesCounts()
    {
        var summary = Reviews.Summarize(new ReviewTotals
        {
            Rating = 4.1,
            TotalCount = 14,
            Counts = [new() { Rating = 5, Count = 8 }, new() { Rating = 4, Count = 3 }, new() { Rating = 3, Count = 1 }, new() { Rating = 2, Count = 1 }, new() { Rating = 1, Count = 1 }],
        });
        Assert.Equal((4.1, 14), (summary.Average, summary.Total));
        Assert.Equal([8, 3, 1, 1, 1], summary.Histogram.Select(bar => bar.Count));
        Assert.Equal(8.0 / 14, summary.Histogram[0].Share, 9);
        Assert.Equal((null, 3), (Reviews.Summarize(null, 3).Average, Reviews.Summarize(null, 3).Total));
    }

    [Fact]
    public void LinksOutOverHttpOnlyAndOnlyForAPlatform()
    {
        Assert.Null(Reviews.Link(From("google", "javascript:alert(1)")));
        Assert.Null(Reviews.Link(From("other", "https://example.com/r")));
        Assert.Null(Reviews.Link(From("google", "https://")));
        Assert.Equal("https://yelp.com/r/1", Reviews.Link(From("yelp", "https://yelp.com/r/1")));
        Assert.Equal(["yelp", "google"], Reviews.SourcesIn([From("yelp", ""), From("google", ""), From("yelp", "")]));
    }

    [Fact]
    public void AReviewNeedsStarsAndWordsAndItsTitleIsCut()
    {
        Assert.Equal("Choose a rating from 1 to 5 stars.", Reviews.Check(0, null, "Great").Error);
        Assert.False(Reviews.Check(5, null, "  ").IsOk);
        Assert.False(Reviews.Check(5, null, new string('x', 5001)).IsOk);
        Assert.Equal(200, Reviews.Check(5, new string('x', 250), "Great").Review?.Title?.Length);
        Assert.Equal(new ReviewInput(4, null, "Great"), Reviews.Check(4, " ", "Great").Review);
    }

    [Fact]
    public void StarsNamesAndDates()
    {
        Assert.Equal("★★★★☆", Reviews.Stars(4.4));
        Assert.Equal("P", Reviews.ReviewerInitial(new Review { Id = "r", ReviewerName = " priya" }));
        Assert.Equal("Anonymous", Reviews.ReviewerName(new Review { Id = "r" }));
        Assert.Equal("Nov 20, 2026", Reviews.Date("2026-11-20T23:30:00Z"));
    }
}

public class ShopAndBlogRequestTests
{
    [Fact]
    public async Task TheGridCarriesCountsByCategoryAndDollars()
    {
        var stub = new Stub(
            """
            {"items":[{"id":"p1","isNew":true}],"categoryCounts":[{"categoryId":"c1","count":2},{"categoryId":null,"count":9}],
             "priceRange":{"minDollars":18,"maxDollars":125}}
            """);
        var grid = await stub.Client.ProductListingAsync(search: "trail", minPriceCents: 2000, minRating: 4);
        Assert.Equal(2, grid.CategoryCounts["c1"]);
        Assert.Equal(125, grid.PriceRange?.MaxDollars);
        Assert.Equal(("1", "2000", "4"), (stub.Request.Query["meta"], stub.Request.Query["minPriceCents"], stub.Request.Query["minRating"]));
        Assert.False(stub.Request.Query.ContainsKey("maxPriceCents"));
    }

    [Fact]
    public async Task ACartLineReadsAndItsOptionsGoOut()
    {
        var stub = new Stub(
            """{"items":[{"id":"l1","productName":"Trainer","variantTitle":"Onyx · Size 42","quantity":2,"subtotal":240}],"itemCount":2}""");
        var cart = await stub.Client.CartAddAsync("v-1", "p1", variantId: "v2", options: new Dictionary<string, string> { ["Size"] = "42" });
        Assert.Equal(("Trainer", 2), (cart.Items[0].Name, cart.Units));
        stub.AssertSent("""{"productId":"p1","quantity":1,"variantId":"v2","options":{"Size":"42"}}""");
        Assert.Equal("v-1", stub.Request.Header("X-BD-Cart-Visitor"));
    }

    [Fact]
    public async Task AnAddOnGoesInAsItsFirstVariant()
    {
        var stub = new Stub("""{"items":[{"id":"a1","addonProductId":"p2","addonName":"Socks","variants":[{"variantId":"v9"}]}]}""");
        var addon = Assert.Single(await stub.Client.ProductAddonsAsync("p1"));
        Assert.Equal(("v9", "Socks"), (addon.FirstVariantId, addon.Name));
    }

    [Fact]
    public async Task CheckoutReadsStripeUrl()
    {
        var stub = new Stub("""{"stripeUrl":"https://checkout.stripe.com/x","sessionId":"cs_1"}""");
        Assert.Equal("https://checkout.stripe.com/x", (await stub.Client.StartCheckoutAsync("v", "a://ok", "a://no")).StripeUrl);
        stub.AssertSent("""{"successUrl":"a://ok","cancelUrl":"a://no"}""");
    }

    [Fact]
    public async Task ACouponGoesOutAsCode()
    {
        var stub = new Stub("""{"items":[],"couponCode":"RUN10"}""");
        Assert.Equal("RUN10", (await stub.Client.CartApplyCouponAsync("v-1", "RUN10")).CouponCode);
        Assert.Equal("cart/coupon", stub.Request.Path);
        stub.AssertSent("""{"code":"RUN10"}""");
    }

    [Fact]
    public async Task LikesSendThePortalsSessionHeader()
    {
        var stub = new Stub("""{"liked":true,"likesCount":3}""");
        var likes = await stub.Client.TogglePostLikeAsync("a b", "tok");
        Assert.Equal((true, 3), (likes.Liked, likes.Count));
        Assert.Equal("tok", stub.Request.Header("X-BD-Session-Token"));
        Assert.Equal("blog/posts/a%20b/like", stub.Request.Path);
    }

    [Fact]
    public async Task AMembersOnlyPostSaysSo()
    {
        var stub = new Stub("""{"post":{"id":"b1","isPinned":true,"tags":["training"]},"access":"paywall"}""");
        var detail = await stub.Client.BlogPostAsync("plan");
        Assert.True(detail.IsPaywalled);
        Assert.Equal(["training"], detail.Post.Tags);
        Assert.Null(stub.Request.Header("X-BD-Session-Token"));
    }

    [Fact]
    public async Task AHeldCommentSaysSo()
    {
        var stub = new Stub("""{"comment":{"id":"c1"},"moderation":{"isApproved":false}}""");
        Assert.False((await stub.Client.PostCommentAsync("plan", "Nice", "tok")).IsApproved);
        stub.AssertSent("""{"content":"Nice"}""");
    }

    [Fact]
    public async Task TheSummarysTotalsComeFromTheHomePageBundle()
    {
        var stub = new Stub("""{"reviews":{"rating":4.1,"totalCount":14,"counts":[{"rating":5,"count":8}]}}""");
        var totals = await stub.Client.ReviewTotalsAsync();
        Assert.Equal((14, 8), (totals?.TotalCount, totals!.Counts[0].Count));
        Assert.Equal("home", stub.Request.Query["pageKey"]);
        Assert.Null(await new Stub("{}").Client.ReviewTotalsAsync());
    }

    [Fact]
    public async Task ProductReviewsReadAnOlderBody()
    {
        var stub = new Stub("""{"items":[{"id":"r1","rating":4,"content":"Wore them all week"}],"avgRating":4.5,"totalCount":2}""");
        Assert.Equal("Wore them all week", (await stub.Client.ProductReviewsAsync("p1")).Items[0].Body);
    }

    [Fact]
    public async Task AFormSentTwiceCarriesItsKeyAndItsCustomer()
    {
        var stub = new Stub("""{"success":true,"replayed":true}""");
        var result = await stub.Client.SubmitFormAsync(
            "todo", new Dictionary<string, string> { ["title"] = "Milk" }, sessionToken: "tok", idempotencyKey: "k1");
        Assert.True(result is { Succeeded: true, Replayed: true });
        Assert.Equal(("tok", "k1"), (stub.Request.Header("X-BD-Session-Token"), stub.Request.Header("Idempotency-Key")));
        stub.AssertSent("""{"data":{"title":"Milk"},"source":"windows-app"}""");
    }
}
