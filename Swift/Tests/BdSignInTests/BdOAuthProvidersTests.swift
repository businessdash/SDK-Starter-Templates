import Testing
@testable import BdSignIn

/// BD_OAUTH_PROVIDERS: which "Continue with …" buttons the app shows.
struct BdOAuthProvidersTests {
    @Test func readsASettingInTheScreensOrder() {
        #expect(BdOAuthProvider.parse("google, apple,DISCORD") == [.apple, .google, .discord])
        #expect(BdOAuthProvider.parse("github myspace") == [.github])
        #expect(BdOAuthProvider.parse("vercel, Microsoft linkedin,slack xero") == [])
    }

    @Test func skipsANameItDoesntKnow() {
        let offered = BdSignInOptions(name: "Gerus", apple: false, google: false, oauth: [.google, .github])
        var withUnknown = offered
        withUnknown.oauth = ["google", "friendster", "github"]
        #expect(withUnknown.oauthProviders == [.google, .github])
        #expect(BdOAuthProvider.allCases == [.apple, .google, .github, .discord])
    }

    @Test func unsetOrEmptyIsNone() {
        for off in [nil, "", "none", " , "] as [String?] {
            #expect(BdOAuthProvider.parse(off).isEmpty)
        }
    }

    @Test func filtersWhatBDOffers() {
        let offered = BdSignInOptions(
            name: "Gerus", apple: true, google: true, oauth: [.apple, .google, .github, .discord]
        )
        #expect(offered.allowing(nil) == offered)
        let chosen = offered.allowing([.google, .discord])
        #expect(chosen.apple == false)
        #expect(chosen.google == true)
        #expect(chosen.oauthProviders == [.google, .discord])
        let none = offered.allowing([])
        #expect(none.apple == false && none.google == false && none.oauthProviders.isEmpty)
    }
}
