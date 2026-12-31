using BusinessDash.SignIn;
using Xunit;

namespace BusinessDash.Tests.SignIn;

/// <summary>The same cases as the Kotlin starter's BdSignInChecksTest.</summary>
public class BdSignInChecksTests
{
    private static string? Problem(BdSignInBox box, string value, bool choosing = false) =>
        BdSignInChecks.Problem(box, value, choosing);

    [Fact]
    public void Email_needs_a_full_address()
    {
        Assert.Equal("Enter your email.", Problem(BdSignInBox.Email, ""));
        Assert.Equal("Enter a full email address, like name@example.com.", Problem(BdSignInBox.Email, "ada@example"));
        Assert.Null(Problem(BdSignInBox.Email, " ada@example.com "));
    }

    [Fact]
    public void Signing_in_needs_a_password_and_choosing_one_needs_ten_characters()
    {
        Assert.Null(Problem(BdSignInBox.Password, "short"));
        Assert.Equal("Enter your password.", Problem(BdSignInBox.Password, ""));
        Assert.Equal("Use at least 10 characters for your password.", Problem(BdSignInBox.Password, "short", true));
        Assert.Equal(
            "Use 256 characters or fewer for your password.",
            Problem(BdSignInBox.NewPassword, new string('x', 257), true));
    }

    [Fact]
    public void A_code_is_six_digits_and_names_have_a_limit()
    {
        Assert.Null(Problem(BdSignInBox.Code, "123456"));
        Assert.NotNull(Problem(BdSignInBox.Code, "12345a"));
        Assert.NotNull(Problem(BdSignInBox.Code, "١٢٣٤٥٦"));
        Assert.NotNull(Problem(BdSignInBox.FirstName, new string('a', 101)));
        Assert.Null(Problem(BdSignInBox.FirstName, ""));
    }

    [Fact]
    public void Refusals_land_on_their_box()
    {
        BdSignInBox[] reset = [BdSignInBox.Code, BdSignInBox.NewPassword];
        Assert.Equal(BdSignInBox.NewPassword, BdSignInChecks.BoxFor("weak_password", reset));
        Assert.Equal(BdSignInBox.Code, BdSignInChecks.BoxFor("code_expired", reset));
        Assert.Null(BdSignInChecks.BoxFor("invalid_credentials", reset));
    }

    [Fact]
    public void The_palette_keeps_the_primary_and_makes_links_read()
    {
        var yellow = new BdColor(0xfa, 0xcc, 0x15);
        var palette = BdSignInPalette.From("#facc15", null);
        Assert.NotNull(palette);
        // The button is the brand's own yellow, with dark text on it.
        Assert.Equal(yellow, palette.Accent);
        Assert.Equal(BdColor.Ink, palette.OnAccent);
        // The link is darkened until it reads on white. On a dark screen it already does.
        Assert.True(palette.LinkLight.Contrast(BdColor.White) >= 4.5);
        Assert.Equal(yellow, palette.LinkDark);
        Assert.Null(BdSignInPalette.From("blue", "#000000"));
        // A secondary colours the links.
        Assert.Equal(new BdColor(0x1d, 0x4e, 0xd8), BdSignInPalette.From("#111827", "#1d4ed8")!.LinkLight);
        Assert.Equal(BdColor.White, BdColor.Parse("#FFF"));
    }
}
