import Foundation
import Testing
@testable import BdSignIn
#if canImport(AppKit)
import AppKit
#endif

/// The provider buttons' artwork ships inside the package, so an app that
/// adds BdSignIn gets it without copying files. These fail if a resource
/// stops being bundled.
struct BdProviderButtonsTests {
    @Test func googleSansAndItsLicenceAreBundled() {
        #expect(Bundle.module.url(forResource: "GoogleSans-Medium", withExtension: "ttf") != nil)
        #expect(Bundle.module.url(forResource: "GoogleSans-OFL", withExtension: "txt") != nil)
        // The file's weight is Medium (500) though its own name says
        // "GoogleSans-Regular", so the name is read from the file, not assumed.
        #expect(BdGoogleSans.name != nil)
    }

    #if canImport(AppKit)
    @Test func theGoogleGAndDiscordSymbolAreBundled() throws {
        let g = try #require(Bundle.module.image(forResource: "GoogleG"))
        #expect(g.size == NSSize(width: 20, height: 20))
        let discord = try #require(Bundle.module.image(forResource: "DiscordSymbolWhite"))
        // Discord's file is 126.644 × 96: shown whole, in its own proportions.
        #expect(abs(discord.size.width / discord.size.height - 126.644 / 96) < 0.01)
    }
    #endif

    @Test func everyProviderButtonIsTheSameHeight() {
        #expect(bdProviderButtonHeight == 44)
        #expect(bdProviderButtonRadius == 12)
    }
}
