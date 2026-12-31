namespace BusinessDash.SignIn;

/// <summary>Every word the sign-in screen shows. <c>{0}</c> is the business's name,
/// or the email on the code step.</summary>
public sealed record BdSignInStrings
{
    public string SignInTitle { get; init; } = "Sign in to {0}";
    public string CreateTitle { get; init; } = "Create your {0} account";
    public string CreateSubtitle { get; init; } = "Your account with {0}. We'll email you a code to confirm it.";

    // The titles while there's no name to show: none given, and BusinessDash's not loaded yet.
    public string SignInTitleNoName { get; init; } = "Sign in";
    public string CreateTitleNoName { get; init; } = "Create your account";
    public string CreateSubtitleNoName { get; init; } = "We'll email you a code to confirm it.";

    public string ForgotTitle { get; init; } = "Reset your password";
    public string ForgotSubtitle { get; init; } = "Enter your email and we'll send you a code.";
    public string CodeTitle { get; init; } = "Check your email";
    public string CodeSubtitle { get; init; } = "We sent a 6-digit code to {0}.";
    public string CodeResetSubtitle { get; init; } = "We sent a 6-digit code to {0}. Enter it with your new password.";
    public string Email { get; init; } = "Email";
    public string Password { get; init; } = "Password";
    public string NewPassword { get; init; } = "New password";
    public string FirstName { get; init; } = "First name";
    public string LastName { get; init; } = "Last name";
    public string Code { get; init; } = "6-digit code";
    public string PasswordRule { get; init; } = "At least 10 characters.";
    public string Show { get; init; } = "Show";
    public string Hide { get; init; } = "Hide";
    public string SignIn { get; init; } = "Sign in";
    public string CreateAccount { get; init; } = "Create account";
    public string SendCode { get; init; } = "Send code";
    public string Confirm { get; init; } = "Continue";
    public string ResendCode { get; init; } = "Send a new code";
    public string CodeResent { get; init; } = "A new code is on its way.";
    public string ForgotPassword { get; init; } = "Forgot password?";
    public string NoAccount { get; init; } = "New here? Create an account";
    public string HaveAccount { get; init; } = "Already have an account? Sign in";
    public string BackToSignIn { get; init; } = "Back to sign in";
    public string Or { get; init; } = "or";
    public string ContinueWithApple { get; init; } = "Continue with Apple";
    public string ContinueWithGoogle { get; init; } = "Continue with Google";
    public string ContinueWithGitHub { get; init; } = "Continue with GitHub";
    public string ContinueWithDiscord { get; init; } = "Continue with Discord";
    public string EnterEmail { get; init; } = "Enter your email.";
    public string InvalidEmail { get; init; } = "Enter a full email address, like name@example.com.";
    public string EnterPassword { get; init; } = "Enter your password.";
    public string EnterCode { get; init; } = "Enter the 6-digit code from the email.";
    public string PasswordTooShort { get; init; } = "Use at least 10 characters for your password.";
    public string PasswordTooLong { get; init; } = "Use 256 characters or fewer for your password.";
    public string NameTooLong { get; init; } = "Use 100 characters or fewer.";
    public string OAuthFailed { get; init; } = "Sign-in didn't finish. Try again.";

    /// <summary>While a provider's sign-in is open in the browser.</summary>
    public string OAuthWaiting { get; init; } = "Finish signing in in your browser.";
    public string Cancel { get; init; } = "Cancel";

    /// <summary>What the browser shows once it has handed the sign-in back.</summary>
    public string BrowserDone { get; init; } = "You can close this tab and go back to the app.";

    public string ContinueWith(BdOAuthProvider provider) => provider switch
    {
        BdOAuthProvider.Apple => ContinueWithApple,
        BdOAuthProvider.Google => ContinueWithGoogle,
        BdOAuthProvider.GitHub => ContinueWithGitHub,
        _ => ContinueWithDiscord,
    };
}
