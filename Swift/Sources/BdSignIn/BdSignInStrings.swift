import SwiftUI

// The sign-in screen's words, brand and start, apart from the screen itself:
// `BdSignInChecks` and an app's own sign-in form use them too, and they build
// on every OS the data layer does (the screen needs the system's web sign-in
// sheet, macOS 13.3 and iOS 16.4).

/// Who the person is signing in to. They see the business, never BD.
public struct BdSignInBrand {
    /// Empty: the business's name as BD knows it.
    public var name: String
    /// Shown above the title, about 88 points square. A square image is clipped to a rounded square.
    /// nil: the business's logo as BD knows it.
    public var logo: Image?
    /// A line under the sign-in title.
    public var tagline: String?
    /// The main button and focus. nil: the business's primary colour from BD
    /// (Settings → Branding), else the app's tint.
    public var tint: Color?
    /// Links. nil: the business's secondary colour from BD, else `tint`.
    public var secondaryTint: Color?

    public init(name: String = "", logo: Image? = nil, tagline: String? = nil, tint: Color? = nil, secondaryTint: Color? = nil) {
        self.name = name
        self.logo = logo
        self.tagline = tagline
        self.tint = tint
        self.secondaryTint = secondaryTint
    }
}

/// Every word the screen shows. `%@` is the business's name.
public struct BdSignInStrings: Sendable {
    public var signInTitle = "Sign in to %@"
    public var createTitle = "Create your %@ account"
    public var createSubtitle = "Your account with %@. We'll email you a code to confirm it."
    /// The titles while there's no name to show (none given, and BD's not loaded yet).
    public var signInTitleNoName = "Sign in"
    public var createTitleNoName = "Create your account"
    public var createSubtitleNoName = "We'll email you a code to confirm it."
    public var forgotTitle = "Reset your password"
    public var forgotSubtitle = "Enter your email and we'll send you a code."
    public var codeTitle = "Check your email"
    public var codeSubtitle = "We sent a 6-digit code to %@."
    public var codeResetSubtitle = "We sent a 6-digit code to %@. Enter it with your new password."
    public var email = "Email"
    public var password = "Password"
    public var newPassword = "New password"
    public var firstName = "First name"
    public var lastName = "Last name"
    public var code = "6-digit code"
    public var passwordRule = "At least 10 characters."
    public var signIn = "Sign in"
    public var createAccount = "Create account"
    public var sendCode = "Send code"
    public var confirm = "Continue"
    public var resendCode = "Send a new code"
    public var codeResent = "A new code is on its way."
    public var forgotPassword = "Forgot password?"
    public var noAccount = "New here? Create an account"
    public var haveAccount = "Already have an account? Sign in"
    public var backToSignIn = "Back to sign in"
    public var or = "or"
    public var continueWithApple = "Continue with Apple"
    public var continueWithGoogle = "Continue with Google"
    public var continueWithGitHub = "Continue with GitHub"
    public var continueWithDiscord = "Continue with Discord"
    public var enterEmail = "Enter your email."
    public var invalidEmail = "Enter a full email address, like name@example.com."
    public var enterPassword = "Enter your password."
    public var enterCode = "Enter the 6-digit code from the email."
    public var passwordTooShort = "Use at least 10 characters for your password."
    public var passwordTooLong = "Use 256 characters or fewer for your password."
    public var nameTooLong = "Use 100 characters or fewer."

    public init() {}
}

/// Where the screen opens.
public enum BdSignInStart: Sendable {
    case signIn, createAccount
}

/// Gets a Google ID token with the app's own Google sign-in (Google's SDK, or
/// Credential Manager on Android). Return the raw nonce if you set one.
public typealias BdGoogleIDToken = @MainActor () async throws -> (idToken: String, nonce: String?)
