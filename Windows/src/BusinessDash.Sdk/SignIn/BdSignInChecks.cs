using System.Text.RegularExpressions;

namespace BusinessDash.SignIn;

/// <summary>The boxes the sign-in screen can show.</summary>
public enum BdSignInBox { FirstName, LastName, Email, Password, Code, NewPassword }

/// <summary>
/// What's wrong with one box, or null: the same rules as <c>&lt;BdSignIn&gt;</c> on
/// the web and BusinessDash's own <c>auth/customer/</c> routes. The screen checks a
/// box when the person leaves it, and every box when they press the button.
/// BusinessDash checks again on its side.
/// </summary>
public static partial class BdSignInChecks
{
    /// <summary>A new password's shortest length.</summary>
    public const int MinPasswordLength = 10;
    public const int MaxPasswordLength = 256;
    public const int MaxEmailLength = 320;
    public const int MaxNameLength = 100;

    /// <summary>Something @ something . at least two letters.</summary>
    [GeneratedRegex(@"^[^\s@]+@[^\s@]+\.[^\s@]{2,}\z")]
    private static partial Regex EmailPattern();

    /// <param name="newPassword">The password box is choosing one (a new account), so
    /// the shortest length applies.</param>
    public static string? Problem(BdSignInBox box, string value, bool newPassword, BdSignInStrings? strings = null)
    {
        strings ??= new BdSignInStrings();
        switch (box)
        {
            case BdSignInBox.FirstName or BdSignInBox.LastName:
                return value.Trim().Length > MaxNameLength ? strings.NameTooLong : null;
            case BdSignInBox.Email:
                var email = value.Trim();
                if (email.Length == 0) return strings.EnterEmail;
                return email.Length > MaxEmailLength || !EmailPattern().IsMatch(email) ? strings.InvalidEmail : null;
            case BdSignInBox.Password when !newPassword:
                if (value.Length == 0) return strings.EnterPassword;
                return value.Length > MaxPasswordLength ? strings.PasswordTooLong : null;
            case BdSignInBox.Password or BdSignInBox.NewPassword:
                if (value.Length < MinPasswordLength) return strings.PasswordTooShort;
                return value.Length > MaxPasswordLength ? strings.PasswordTooLong : null;
            default:
                return value.Length == 6 && value.All(char.IsAsciiDigit) ? null : strings.EnterCode;
        }
    }

    /// <summary>The box one of BusinessDash's refusals is about, so it shows under it.</summary>
    public static BdSignInBox? BoxFor(string code, IReadOnlyCollection<BdSignInBox> shown)
    {
        BdSignInBox[] candidates = code switch
        {
            "weak_password" or "password_too_short" => [BdSignInBox.NewPassword, BdSignInBox.Password],
            "invalid_code" or "code_expired" => [BdSignInBox.Code],
            "invalid_email" => [BdSignInBox.Email],
            _ => [],
        };
        foreach (var box in candidates)
        {
            if (shown.Contains(box)) return box;
        }

        return null;
    }
}
