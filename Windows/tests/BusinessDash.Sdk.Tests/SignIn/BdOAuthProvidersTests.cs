using BusinessDash.SignIn;
using Xunit;

namespace BusinessDash.Tests.SignIn;

/// <summary>Which "Continue with …" buttons the app shows.</summary>
public class BdOAuthProvidersTests
{
    [Fact]
    public void Reads_a_setting_in_the_screens_order()
    {
        Assert.Equal(
            [BdOAuthProvider.Apple, BdOAuthProvider.Google, BdOAuthProvider.Discord],
            BdOAuthProviders.Parse("google, apple,DISCORD"));
        Assert.Equal([BdOAuthProvider.GitHub], BdOAuthProviders.Parse("github myspace"));
        // Not available yet: a setting that names them adds nothing.
        Assert.Empty(BdOAuthProviders.Parse("vercel, Microsoft linkedin,slack xero"));
    }

    [Fact]
    public void Knows_only_the_available_providers()
    {
        Assert.Equal(["apple", "google", "github", "discord"], BdOAuthProviders.All.Select(p => p.Wire()));
        Assert.Null(BdOAuthProviders.FromWire("microsoft"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("none")]
    [InlineData(" , ")]
    public void Unset_or_empty_is_none(string? setting) => Assert.Empty(BdOAuthProviders.Parse(setting));

    [Fact]
    public void Filters_what_BusinessDash_offers()
    {
        var offered = new BdSignInOptions { OAuth = BdOAuthProviders.All };
        Assert.Same(offered, offered.Allowing(null));
        Assert.Equal(
            [BdOAuthProvider.Google, BdOAuthProvider.Discord],
            offered.Allowing([BdOAuthProvider.Google, BdOAuthProvider.Discord]).OAuth);
        Assert.Empty(offered.Allowing([]).OAuth);
    }
}
