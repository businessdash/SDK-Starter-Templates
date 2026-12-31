using System.Net;
using System.Text;

namespace BusinessDash.Sdk.Tests;

/// <summary>The same rules as the Swift and Kotlin clients' logo tests.</summary>
public sealed class LogoCacheTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("logos").FullName;
    private readonly Server _server = new();
    private readonly BdClient _client;
    private readonly BdLogoCache _cache;

    public LogoCacheTests()
    {
        _client = new BdClient("https://bd.test", "pk_test", "site-1", _server);
        _cache = new BdLogoCache(_folder);
    }

    /// <summary>The picture's text is its ETag too, as a file host's is.</summary>
    private sealed class Server : HttpMessageHandler
    {
        /// <summary>What the dashboard has; null means no connection.</summary>
        public string? Branding = "{}";
        public Dictionary<string, string> Pictures = [];
        public readonly List<string> Asked = [];
        public readonly List<string> KeysSentToFiles = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) =>
            Task.FromResult(Answer(request));

        private HttpResponseMessage Answer(HttpRequestMessage request)
        {
            var url = request.RequestUri!;
            if (url.Host == "bd.test")
            {
                Asked.Add("branding");
                return Branding is null
                    ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) { Content = new StringContent("") }
                    : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Branding) };
            }

            if (request.Headers.Authorization is { } key) KeysSentToFiles.Add(key.ToString());
            var picture = Pictures.GetValueOrDefault(url.ToString());
            var tag = $"\"{picture}\"";
            var status = picture is null ? HttpStatusCode.NotFound
                : request.Headers.IfNoneMatch.ToString() == tag ? HttpStatusCode.NotModified
                : HttpStatusCode.OK;
            Asked.Add($"{url.Segments[^1]} {(int)status}");
            var response = new HttpResponseMessage(status)
            {
                Content = new ByteArrayContent(
                    status == HttpStatusCode.OK ? Encoding.UTF8.GetBytes(picture!) : []),
            };
            response.Content.Headers.ContentType = new("image/png");
            if (picture is not null) response.Headers.ETag = new(tag);
            return response;
        }
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string? Shown(BdLogoKind logo, BdLogoCache? cache = null) =>
        (cache ?? _cache).Bytes(logo, "site-1") is { } bytes ? Encoding.UTF8.GetString(bytes) : null;

    private Task<bool> CheckNow(BdLogoCache? cache = null) =>
        (cache ?? _cache).RefreshAsync(_client, TimeSpan.Zero);

    [Fact]
    public async Task ALogoChangedInTheDashboardReplacesTheOneKept()
    {
        _server.Branding = """{"orgIcon":"https://f.test/a.png","companyLogoUrl":"https://f.test/wide.png"}""";
        _server.Pictures = new()
        {
            ["https://f.test/a.png"] = "old", ["https://f.test/wide.png"] = "wide", ["https://f.test/b.png"] = "new",
        };
        Assert.True(await _cache.RefreshAsync(_client));
        Assert.Equal("old", Shown(BdLogoKind.App));
        Assert.Equal("wide", Shown(BdLogoKind.Company));

        _server.Branding = """{"orgIcon":"https://f.test/b.png","companyLogoUrl":"https://f.test/wide.png"}""";
        Assert.True(await CheckNow());
        Assert.Equal("new", Shown(BdLogoKind.App));
        // The old picture is gone from the disk: two logos and the index.
        Assert.Equal(3, Directory.GetFiles(Path.Combine(_folder, "site-1")).Length);
        Assert.Empty(_server.KeysSentToFiles);
    }

    [Fact]
    public async Task ANewPictureAtTheSameAddressIsNoticedAndAnUnchangedOneIsnt()
    {
        _server.Branding = """{"orgIcon":"https://f.test/a.png"}""";
        _server.Pictures = new() { ["https://f.test/a.png"] = "one" };
        await _cache.RefreshAsync(_client);
        Assert.False(await CheckNow());
        _server.Pictures = new() { ["https://f.test/a.png"] = "two" };
        Assert.True(await CheckNow());
        Assert.Equal("two", Shown(BdLogoKind.App));
        Assert.Equal(["branding", "a.png 200", "branding", "a.png 304", "branding", "a.png 200"], _server.Asked);
    }

    [Fact]
    public async Task WithNoConnectionTheLastLogoStaysOnAFreshLaunchToo()
    {
        _server.Branding = """{"orgIcon":"https://f.test/a.png","orgName":"Acme"}""";
        _server.Pictures = new() { ["https://f.test/a.png"] = "kept" };
        await _cache.RefreshAsync(_client);
        _server.Branding = null;
        var relaunched = new BdLogoCache(_folder);
        Assert.False(await CheckNow(relaunched));
        Assert.Equal("kept", Shown(BdLogoKind.App, relaunched));
        Assert.Equal("Acme", relaunched.Branding("site-1")?.Name);
    }

    [Fact]
    public async Task ANewLogoThatCantBeDownloadedLeavesTheOldOneAndIsTriedAgain()
    {
        _server.Branding = """{"orgIcon":"https://f.test/a.png"}""";
        _server.Pictures = new() { ["https://f.test/a.png"] = "old" };
        await _cache.RefreshAsync(_client);
        _server.Branding = """{"orgIcon":"https://f.test/b.png"}""";
        Assert.False(await CheckNow());
        Assert.Equal("old", Shown(BdLogoKind.App));
        _server.Pictures["https://f.test/b.png"] = "new";
        Assert.True(await CheckNow());
        Assert.Equal("new", Shown(BdLogoKind.App));
    }

    [Fact]
    public async Task ALogoRemovedInTheDashboardGoes()
    {
        _server.Branding = """{"orgIcon":"https://f.test/a.png"}""";
        _server.Pictures = new() { ["https://f.test/a.png"] = "old" };
        await _cache.RefreshAsync(_client);
        _server.Branding = """{"orgIcon":null}""";
        Assert.True(await CheckNow());
        Assert.Null(Shown(BdLogoKind.App));
    }

    [Fact]
    public async Task ManyChecksWithinTheIntervalAreOneRequest()
    {
        _server.Branding = """{"orgIcon":"https://f.test/a.png"}""";
        _server.Pictures = new() { ["https://f.test/a.png"] = "one" };
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => _cache.RefreshAsync(_client)));
        await _cache.RefreshAsync(_client);
        Assert.Equal(["branding", "a.png 200"], _server.Asked);
    }

    [Fact]
    public void EachLogoFallsBackToTheNearestOneAndOnlyHttpsCounts()
    {
        var one = new BdBranding
        {
            LogoUrl = "https://f.test/site.png", FaviconUrl = "https://f.test/fav.png", OrgIcon = "http://f.test/x.png",
        };
        Assert.Equal("https://f.test/fav.png", one.UrlFor(BdLogoKind.App));
        Assert.Equal("https://f.test/site.png", one.UrlFor(BdLogoKind.Company));
        Assert.Null(new BdBranding { OrgIcon = "/api/f/x.png" }.UrlFor(BdLogoKind.App));
    }
}
