using System.ComponentModel;
using System.Diagnostics;
using System.Text.RegularExpressions;
using BusinessDash;

namespace BdStarter;

/// <summary>
/// Opens an address outside the app. Addresses come from posts and reviews, and Windows
/// would run a file or another program's link just as happily, so only web, mail and
/// phone addresses go through.
/// </summary>
public static partial class Links
{
    /// <summary>The address when it's one this app opens, else null.</summary>
    public static string? Safe(string? link) =>
        Reviews.SafeWebUrl(link) ?? (link is not null && MailOrPhone().IsMatch(link) ? link : null);

    /// <summary>False when it isn't one of those, or nothing on this computer opens it.</summary>
    public static bool Open(string link)
    {
        if (Safe(link) is not { } safe) return false;
        try
        {
            using var _ = Process.Start(new ProcessStartInfo(safe) { UseShellExecute = true });
            return true;
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }

    [GeneratedRegex(@"^(mailto:[^\s""]+|tel:[+0-9().-]+)\z", RegexOptions.IgnoreCase)]
    private static partial Regex MailOrPhone();
}
