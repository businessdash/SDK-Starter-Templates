import Foundation

/// Where an app gets its BD settings.
///
/// There is no `.env` in an app bundle. The idiomatic place is Info.plist,
/// populated from an `.xcconfig` so the values aren't hard-coded in a file
/// people commit. `BdStarter.xcconfig` in this starter shows the shape.
///
/// Only the publishable token belongs here. A secret `bd_…` in Info.plist is
/// a secret in the App Store — `BdClient.init` traps if you try.
public struct BdConfiguration: Sendable {
    public let host: URL
    public let publishableKey: String
    public let siteID: String
    public let authCallbackURL: String?
    /// The business's website, for share links (`<site>/store/<id>`,
    /// `<site>/blog/<slug>`). Optional: without it there is nothing to share.
    public let siteURL: URL?
    /// Which "Continue with …" buttons the sign-in screen shows, as written:
    /// `google,apple,discord`. nil or empty: email and password only. Read it
    /// with `BdOAuthProvider.parse` (BdSignIn).
    public let oauthProviders: String?

    public init(
        host: URL, publishableKey: String, siteID: String, authCallbackURL: String? = nil, siteURL: URL? = nil,
        oauthProviders: String? = nil
    ) {
        self.host = host
        self.publishableKey = publishableKey
        self.siteID = siteID
        self.authCallbackURL = authCallbackURL
        self.siteURL = siteURL
        self.oauthProviders = oauthProviders
    }

    /// Reads `BDHost`, `BDPublishableKey`, `BDSiteID`, and optionally
    /// `BDAuthCallbackURL`, `BDSiteURL` and `BDOAuthProviders` from the main
    /// bundle.
    ///
    /// Returns `nil` when they're absent, which is a supported state: the
    /// starter renders local fallback content and shows a setup notice rather
    /// than crashing on launch. A starter you can't run before signing up
    /// isn't a starter.
    public static func fromInfoPlist(bundle: Bundle = .main) -> BdConfiguration? {
        func string(_ key: String) -> String? {
            (bundle.object(forInfoDictionaryKey: key) as? String)?
                .trimmingCharacters(in: .whitespacesAndNewlines)
                .nilIfEmpty
        }

        // Host has a sensible default; the key and site id do not — without
        // those there is nothing to talk to.
        let hostString = string("BDHost") ?? "https://businessdash.us"

        guard
            let host = URL(string: hostString),
            let key = string("BDPublishableKey"),
            let siteID = string("BDSiteID")
        else { return nil }

        return BdConfiguration(
            host: host,
            publishableKey: key,
            siteID: siteID,
            authCallbackURL: string("BDAuthCallbackURL"),
            // A value an xcconfig cut at `//` ("https:") has no host: no links.
            siteURL: string("BDSiteURL").flatMap(URL.init(string:)).flatMap { $0.host() == nil ? nil : $0 },
            oauthProviders: string("BDOAuthProviders")
        )
    }

    public var client: BdClient {
        BdClient(
            host: host,
            publishableKey: publishableKey,
            siteID: siteID,
            origin: siteURL.map { "\($0.scheme ?? "https")://\($0.host() ?? "")" }
        )
    }
}
