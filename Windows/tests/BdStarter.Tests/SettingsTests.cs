using BusinessDash.SignIn;

namespace BdStarter.Tests;

public class SettingsTests
{
    private static AppSettings Load(string file, params (string Name, string Value)[] environment) =>
        AppSettings.Load(file, name => environment.FirstOrDefault(each => each.Name == name).Value);

    [Fact]
    public void ReadsNamesValuesQuotesAndComments()
    {
        var settings = Load(
            "\uFEFF# Settings\r\n\r\nBD_PK=pk_live_1   # the publishable one\r\n BD_SITE_ID = \"site # 1\" \r\nBD_ORIGIN='https://example.com'\r\n"
            + "BD_FORM=\r\nBD_QUIZ=#none\r\nBD_SITE_URL=https://example.com/#shop\r\nnot a setting\r\nBD_OAUTH_PROVIDERS=google, apple,nope");
        Assert.Equal(
            ("pk_live_1", "site # 1", "https://example.com", "", ""),
            (settings.PublishableKey, settings.SiteId, settings.Origin, settings.Form, settings.Quiz));
        Assert.Equal("https://example.com/#shop", settings.SiteUrl);
        Assert.Equal("https://businessdash.us", settings.Host);
        Assert.Equal([BdOAuthProvider.Apple, BdOAuthProvider.Google], settings.OAuthProviders);
        Assert.Null(settings.Problem);
    }

    [Fact]
    public void AnEnvironmentVariableWinsAndAnEmptyOneDoesnt()
    {
        var settings = Load("BD_PK=pk_file\nBD_SITE_ID=file", ("BD_PK", "pk_env"), ("BD_SITE_ID", " "));
        Assert.Equal(("pk_env", "file"), (settings.PublishableKey, settings.SiteId));
    }

    [Theory]
    [InlineData("", "bd.env.example")]
    [InlineData("BD_SITE_ID=s\nBD_PK=bd_secret", "pk_")]
    [InlineData("BD_SITE_ID=s\nBD_PK=pk_1\nBD_HOST=businessdash.us", "BD_HOST")]
    public void SaysWhatsWrong(string file, string words)
    {
        var settings = Load(file);
        Assert.False(settings.IsConfigured);
        Assert.Contains(words, settings.Problem);
    }

    [Fact]
    public void NeverReadsASecretKey()
    {
        var asked = new List<string>();
        AppSettings.Load("BD_API_KEY=bd_secret", name =>
        {
            asked.Add(name);
            return null;
        });
        Assert.DoesNotContain("BD_API_KEY", asked);
        Assert.DoesNotContain("bd_secret", Load("BD_API_KEY=bd_secret").ToString());
    }

    /// <summary>The file people copy has every setting the app reads, and no value but the host.</summary>
    [Fact]
    public void TheExampleFileNamesEverySetting()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        var from = Path.GetDirectoryName(ThisFile())!;
        var example = AppSettings.Parse(File.ReadAllText(Path.Combine(from, "../../bd.env.example")));
        var asked = new List<string>();
        AppSettings.Load(null, name =>
        {
            asked.Add(name);
            return null;
        });
        Assert.True(folder.Exists);
        Assert.Equal(asked.Distinct().Order(), example.Keys.Order());
        Assert.All(example.Where(each => each.Key != "BD_HOST"), each => Assert.Equal("", each.Value));
    }

    private static string ThisFile([System.Runtime.CompilerServices.CallerFilePath] string path = "") => path;
}

public class LocalStoreTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("bd-store-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public async Task KeepsValuesAcrossLaunches()
    {
        var path = Path.Combine(_folder, "new", "app.json");
        var store = new FileStore(path);
        store.Set("a", "1");
        store.Set("b", "2");
        store.Set("a", null);
        await store.Saved;
        Assert.Equal((null, "2"), (new FileStore(path).Get("a"), new FileStore(path).Get("b")));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(path)!));
    }

    [Fact]
    public async Task ABrokenFileStartsOver()
    {
        var path = Path.Combine(_folder, "app.json");
        File.WriteAllText(path, "{\"a\":");
        var store = new FileStore(path);
        Assert.Null(store.Get("a"));
        store.Set("a", "1");
        await store.Saved;
        Assert.Equal("1", new FileStore(path).Get("a"));
    }

    [Fact]
    public void TheTokenIsNeverSavedInTheClear()
    {
        var store = new MemoryStore();
        var session = new SessionStore(store, new FlipBox());
        session.Save("tok-1", "Ada Lovelace", "Ada", "u1");
        Assert.DoesNotContain("tok-1", string.Join(' ', store.Values.Values));
        Assert.Equal(("tok-1", "Ada", "u1"), (session.Token, session.FirstName, session.UserId));
        // Another Windows user's, or a hand-edited one.
        store.Set("session.token", "bm90IG91cnM=");
        Assert.Null(session.Token);
        store.Set("session.token", "%%%");
        Assert.Null(session.Token);
        session.Clear();
        Assert.Empty(store.Values);
    }

    [Fact]
    public void ListsHaveALimitAndSurviveOddData()
    {
        var store = new MemoryStore();
        var compare = new SavedList("compare", 2, store);
        foreach (var id in new[] { "a", "b", "c" }) compare.Toggle(new SavedProduct(id, id, null, 100));
        Assert.Equal(["a", "b"], compare.Items.Select(item => item.Id));
        compare.Toggle(compare.Items[0]);
        Assert.Equal(["b"], new SavedList("compare", 2, store).Items.Select(item => item.Id));
        var recent = new SavedList("recent", 2, store);
        foreach (var id in new[] { "a", "b", "a", "c" }) recent.Add(new SavedProduct(id, id, null, null));
        Assert.Equal(["c", "a"], recent.Items.Select(item => item.Id));
        store.Set("odd", """[null,{"Id":"","Name":"x"},{"Id":"ok","Name":"Trainer","PriceCents":1999}]""");
        Assert.Equal("$19.99", Assert.Single(new SavedList("odd", 5, store).Items).Price);
        store.Set("odd", "nope");
        Assert.Empty(new SavedList("odd", 5, store).Items);
    }

    [Theory]
    [InlineData("https://example.com/a", true)]
    [InlineData("mailto:hi@example.com", true)]
    [InlineData("tel:+15551234567", true)]
    [InlineData("file:///C:/Windows/System32/calc.exe", false)]
    [InlineData("ms-settings:display", false)]
    [InlineData("C:\\Windows\\System32\\calc.exe", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData(null, false)]
    public void OnlyWebMailAndPhoneAddressesOpen(string? link, bool opens) => Assert.Equal(opens, Links.Safe(link) is not null);
}
