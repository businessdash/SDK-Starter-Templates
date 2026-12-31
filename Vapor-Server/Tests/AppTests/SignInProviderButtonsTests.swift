import Foundation
import Testing
@testable import App

/// The provider buttons follow each brand's own rules (BD's sdk/brand-buttons).
/// These pin the parts that are easy to break by hand: the artwork that is
/// used, and the colours and sizes the stylesheet gives each button.
struct SignInProviderButtonsTests {
    private var root: URL {
        URL(fileURLWithPath: #filePath).deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent()
    }

    private func css() throws -> String {
        try String(contentsOf: root.appendingPathComponent("Public/bd-sign-in.css"), encoding: .utf8)
    }

    @Test func eachButtonIsALinkWithItsLogoThenItsTitle() {
        for provider in SignInProvider.allCases {
            let html = SignInProviderButton.html(provider, href: "/go", title: "Continue")
            #expect(html.hasPrefix("<a class=\"bd-sign-in__provider bd-sign-in__provider--\(provider.rawValue)\" href=\"/go\">"))
            #expect(html.hasSuffix("<span class=\"bd-sign-in__provider-title\">Continue</span></a>"))
        }
    }

    @Test func googleUsesGooglesOwnGLightAndDark() throws {
        let html = SignInProviderButton.logo(.google)
        #expect(html.contains("media=\"(prefers-color-scheme:dark)\""))
        #expect(html.contains("width=\"20\" height=\"20\""))
        // No hand-drawn four-colour G.
        #expect(!html.contains("<svg"))
        for name in ["light", "dark"] {
            for scale in ["", "-2x", "-3x"] {
                let file = "brand/google-g-\(name)\(scale).png"
                #expect(html.contains("/" + file))
                #expect(FileManager.default.fileExists(atPath: root.appendingPathComponent("Public/" + file).path))
            }
        }
    }

    @Test func discordUsesTheWholeWhiteSymbol() {
        let html = SignInProviderButton.logo(.discord)
        #expect(html.contains("viewBox=\"0 0 126.644 96\""))
        #expect(html.contains("fill=\"#fff\""))
        #expect(html.contains("d=\"M81.15,0c-1.2376,2.1973"))
    }

    @Test func appleHasAWhiteLogoAndABlackOneFromOnePlace() {
        let html = SignInProviderButton.logo(.apple)
        #expect(html.contains(AppleLogoArtwork.white))
        #expect(html.contains(AppleLogoArtwork.black))
        #expect(html.contains("bd-sign-in__apple-logo--white"))
        #expect(html.contains("bd-sign-in__apple-logo--black"))
    }

    @Test func theStylesheetHasEachBrandsNumbers() throws {
        let css = try css()
        // Every button the same height.
        #expect(css.contains("--bd-sign-in-provider-height:44px"))
        // Google, light then dark.
        #expect(css.contains("border:1px solid #747775;color:#1f1f1f;font:500 14px/20px \"Google Sans\",Roboto,"))
        #expect(css.contains("background:#131314"))
        #expect(css.contains("border-color:#8e918f;color:#e3e3e3"))
        #expect(css.contains(".bd-sign-in__provider--google{gap:10px;padding:0 12px;"))
        // Apple: the title is 43% of the height.
        #expect(css.contains("calc(var(--bd-sign-in-provider-height)*.43)"))
        // Discord: Blurple, and the symbol 18px tall.
        #expect(css.contains(".bd-sign-in__provider--discord,.bd-sign-in__provider--discord:hover{background:#5865f2}"))
        #expect(css.contains("width:auto;height:18px"))
    }
}
