import Foundation
import Testing
@testable import App

/// BD_OAUTH_PROVIDERS: which "Continue with …" buttons the site shows.
struct OAuthProvidersTests {
    @Test func readsASettingInTheScreensOrder() {
        #expect(SignInProvider.parse("google, apple,DISCORD") == [.apple, .google, .discord])
        #expect(SignInProvider.parse("github myspace") == [.github])
        #expect(SignInProvider.parse("vercel, Microsoft linkedin,slack xero") == [])
    }

    @Test func onlyTheAvailableProviders() {
        #expect(SignInProvider.allCases == [.apple, .google, .github, .discord])
        #expect(SignInWords.continueWith(.discord) == "Continue with Discord")
    }

    @Test func unsetOrEmptyIsNone() {
        for off in [nil, "", "none", " , "] as [String?] {
            #expect(SignInProvider.parse(off).isEmpty)
        }
    }

    @Test func filtersWhatBDOffers() throws {
        let offered = try JSONDecoder().decode(JSONValue.self, from: Data("""
            {"name":"Gerus","apple":true,"google":true,"oauth":["apple","google","github","discord"]}
            """.utf8))
        let chosen = AccountController.chosenOptions(offered, chosen: [.google, .discord])
        #expect(chosen["oauth"] == .array([.string("google"), .string("discord")]))
        #expect(chosen["apple"] == .bool(false))
        #expect(chosen["google"] == .bool(true))
        #expect(chosen.string("name") == "Gerus")
        #expect(AccountController.chosenOptions(offered, chosen: [])["oauth"] == .array([]))
    }
}
