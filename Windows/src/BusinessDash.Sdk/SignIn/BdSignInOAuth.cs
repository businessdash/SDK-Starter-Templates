using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace BusinessDash.SignIn;

/// <summary>
/// "Continue with …": the provider's page opens in the person's own browser, where
/// they may already be signed in (Google refuses web pages embedded in an app), and
/// comes back to a <see cref="BdLoopback"/> address with a code that only this
/// sign-in's PKCE verifier can redeem.
/// </summary>
public static class BdSignInOAuth
{
    /// <summary>How long to wait for the browser before giving up.</summary>
    public static TimeSpan Patience { get; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// The whole trip. Null when the person cancelled at the provider.
    /// </summary>
    /// <param name="open">Opens an address in the browser. Tests pass their own.</param>
    public static async Task<BdSignInSession?> SignInAsync(
        IBdSignInBackend backend,
        BdOAuthProvider provider,
        BdSignInStrings? strings = null,
        Action<string>? open = null,
        CancellationToken cancel = default)
    {
        strings ??= new BdSignInStrings();
        using var loopback = new BdLoopback(strings.BrowserDone);
        var (verifier, challenge) = NewPkcePair();
        var url = await backend.StartOAuthAsync(provider, loopback.Url, challenge, cancel);
        (open ?? OpenBrowser)(url);

        BdLoopbackReturn back;
        using (var patience = CancellationTokenSource.CreateLinkedTokenSource(cancel))
        {
            patience.CancelAfter(Patience);
            try
            {
                back = await loopback.WaitAsync(patience.Token);
            }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
            {
                throw new BdSignInException("timed_out", strings.OAuthFailed);
            }
        }

        if (back["bd_oauth_code"] is { Length: > 0 } code) return await backend.FinishOAuthAsync(code, verifier, cancel);
        if (back["bd_oauth_error"] == "cancelled") return null;
        var message = back["bd_oauth_message"];
        throw new BdSignInException("oauth_failed", string.IsNullOrEmpty(message) ? strings.OAuthFailed : message);
    }

    /// <summary>Opens a web address in the default browser. Anything that isn't
    /// http(s) is refused: Windows would run it.</summary>
    public static void OpenBrowser(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var address) || address.Scheme is not ("https" or "http"))
        {
            throw BdSignInException.Unavailable();
        }

        try
        {
            using var _ = Process.Start(new ProcessStartInfo(address.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException)
        {
            throw new BdSignInException(
                "no_browser", "There's no browser on this computer to sign in with. Use your email instead.");
        }
    }

    /// <summary>A PKCE pair (RFC 7636, S256): the verifier stays here, the challenge goes to BusinessDash.</summary>
    public static (string Verifier, string Challenge) NewPkcePair()
    {
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(32));
        return (verifier, Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))));
    }

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
