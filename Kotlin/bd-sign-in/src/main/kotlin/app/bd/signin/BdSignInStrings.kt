package app.bd.signin

import androidx.compose.runtime.Immutable

// Its own file, apart from the screen, so BdSignInChecks (and an app that copies only the checks and the backend)
// needs the words and not the whole Compose screen.

/** Every word the screen shows. `%s` is the business's name (or the email, on the code step). */
@Immutable
public data class BdSignInStrings(
    val signInTitle: String = "Sign in to %s",
    val createTitle: String = "Create your %s account",
    val createSubtitle: String = "Your account with %s. We'll email you a code to confirm it.",
    /** The titles while there's no name to show (none given, and BD's not loaded yet). */
    val signInTitleNoName: String = "Sign in",
    val createTitleNoName: String = "Create your account",
    val createSubtitleNoName: String = "We'll email you a code to confirm it.",
    val forgotTitle: String = "Reset your password",
    val forgotSubtitle: String = "Enter your email and we'll send you a code.",
    val codeTitle: String = "Check your email",
    val codeSubtitle: String = "We sent a 6-digit code to %s.",
    val codeResetSubtitle: String = "We sent a 6-digit code to %s. Enter it with your new password.",
    val email: String = "Email",
    val password: String = "Password",
    val newPassword: String = "New password",
    val firstName: String = "First name",
    val lastName: String = "Last name",
    val code: String = "6-digit code",
    val passwordRule: String = "At least 10 characters.",
    val show: String = "Show",
    val hide: String = "Hide",
    val signIn: String = "Sign in",
    val createAccount: String = "Create account",
    val sendCode: String = "Send code",
    val confirm: String = "Continue",
    val resendCode: String = "Send a new code",
    val codeResent: String = "A new code is on its way.",
    val forgotPassword: String = "Forgot password?",
    val noAccount: String = "New here? Create an account",
    val haveAccount: String = "Already have an account? Sign in",
    val backToSignIn: String = "Back to sign in",
    val or: String = "or",
    val continueWithApple: String = "Continue with Apple",
    val continueWithGoogle: String = "Continue with Google",
    val continueWithGitHub: String = "Continue with GitHub",
    val continueWithDiscord: String = "Continue with Discord",
    val enterEmail: String = "Enter your email.",
    val invalidEmail: String = "Enter a full email address, like name@example.com.",
    val enterPassword: String = "Enter your password.",
    val enterCode: String = "Enter the 6-digit code from the email.",
    val passwordTooShort: String = "Use at least 10 characters for your password.",
    val passwordTooLong: String = "Use 256 characters or fewer for your password.",
    val nameTooLong: String = "Use 100 characters or fewer.",
    val oauthFailed: String = "Sign-in didn't finish. Try again.",
    val oauthLost: String = "That sign-in started somewhere else. Try again.",
)
