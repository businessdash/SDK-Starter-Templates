import Foundation

/// "Continue with Apple / Google / Discord", each drawn to its owner's rules
/// for a sign-in button. A brand's button is the brand's, not the site's: its
/// colours, logo and wording never take the business's colours.
///
/// The rules, numbers and artwork are BD's `sdk/brand-buttons` (its README is
/// the source). This file is the markup and the logos; the colours, sizes and
/// spacing are the "Provider buttons" block at the end of
/// `Public/bd-sign-in.css`. Every button is 44px tall and the full width.
///
/// - Google:  the standard colour "G" (Google's own PNGs, `Public/brand/`), the
///            light one on the white button and the dark one on the #131314
///            button, picked by `prefers-color-scheme`.
/// - Apple:   black with a white logo on a light page, white with a black logo
///            on a dark one. The logo comes from `AppleLogoArtwork`, below.
/// - Discord: Discord's white symbol, whole and unaltered, on Blurple.
/// - GitHub and any other: a neutral button of the same height.
enum SignInProviderButton {
    /// One provider's link. `href` and `title` arrive already escaped.
    static func html(_ provider: SignInProvider, href: String, title: String) -> String {
        "<a class=\"bd-sign-in__provider bd-sign-in__provider--\(provider.rawValue)\" href=\"\(href)\">"
            + logo(provider)
            + "<span class=\"bd-sign-in__provider-title\">\(title)</span></a>"
    }

    static func logo(_ provider: SignInProvider) -> String {
        switch provider {
        case .apple:
            // Both are in the page; the stylesheet shows the one that matches the fill.
            "<span class=\"bd-sign-in__apple-logo bd-sign-in__apple-logo--white\" aria-hidden=\"true\">\(AppleLogoArtwork.white)</span>"
                + "<span class=\"bd-sign-in__apple-logo bd-sign-in__apple-logo--black\" aria-hidden=\"true\">\(AppleLogoArtwork.black)</span>"
        case .google: googleG
        case .github: githubMark
        case .discord: discordSymbol
        }
    }

    /// Google's "G": 20×20, never recoloured or redrawn. The files are cut,
    /// unaltered, from Google's own button images (`sdk/brand-buttons/google`):
    /// the G on white, and the G on #131314 for the dark button.
    static let googleG = """
        <picture class="bd-sign-in__google-g">\
        <source media="(prefers-color-scheme:dark)" srcset="/brand/google-g-dark.png 1x,/brand/google-g-dark-2x.png 2x,/brand/google-g-dark-3x.png 3x">\
        <img src="/brand/google-g-light.png" srcset="/brand/google-g-light.png 1x,/brand/google-g-light-2x.png 2x,/brand/google-g-light-3x.png 3x" width="20" height="20" alt="">\
        </picture>
        """

    /// Discord's white symbol: the path of `sdk/brand-buttons/discord/Discord-Symbol-White.svg`
    /// (126.644 × 96), character for character. 18px tall beside the word "Discord".
    static let discordSymbol = ##"<svg class="bd-sign-in__discord-symbol" xmlns="http://www.w3.org/2000/svg" viewBox="0 0 126.644 96" width="23.75" height="18" aria-hidden="true"><path fill="#fff" d="M81.15,0c-1.2376,2.1973-2.3489,4.4704-3.3591,6.794-9.5975-1.4396-19.3718-1.4396-28.9945,0-.985-2.3236-2.1216-4.5967-3.3591-6.794-9.0166,1.5407-17.8059,4.2431-26.1405,8.0568C2.779,32.5304-1.6914,56.3725.5312,79.8863c9.6732,7.1476,20.5083,12.603,32.0505,16.0884,2.6014-3.4854,4.8998-7.1981,6.8698-11.0623-3.738-1.3891-7.3497-3.1318-10.8098-5.1523.9092-.6567,1.7932-1.3386,2.6519-1.9953,20.281,9.547,43.7696,9.547,64.0758,0,.8587.7072,1.7427,1.3891,2.6519,1.9953-3.4601,2.0457-7.0718,3.7632-10.835,5.1776,1.97,3.8642,4.2683,7.5769,6.8698,11.0623,11.5419-3.4854,22.3769-8.9156,32.0509-16.0631,2.626-27.2771-4.496-50.9172-18.817-71.8548C98.9811,4.2684,90.1918,1.5659,81.1752.0505l-.0252-.0505ZM42.2802,65.4144c-6.2383,0-11.4159-5.6575-11.4159-12.6535s4.9755-12.6788,11.3907-12.6788,11.5169,5.708,11.4159,12.6788c-.101,6.9708-5.026,12.6535-11.3907,12.6535ZM84.3576,65.4144c-6.2637,0-11.3907-5.6575-11.3907-12.6535s4.9755-12.6788,11.3907-12.6788,11.4917,5.708,11.3906,12.6788c-.101,6.9708-5.026,12.6535-11.3906,12.6535Z"/></svg>"##

    /// GitHub has no button rules of its own: the neutral button's mark.
    static let githubMark = ##"<svg viewBox="0 0 24 24" aria-hidden="true" fill="currentColor"><path d="M12 .5a11.5 11.5 0 0 0-3.64 22.41c.58.1.79-.25.79-.56v-2c-3.2.7-3.88-1.37-3.88-1.37-.52-1.33-1.28-1.69-1.28-1.69-1.05-.71.08-.7.08-.7 1.16.08 1.77 1.19 1.77 1.19 1.03 1.77 2.7 1.26 3.36.96.1-.75.4-1.26.73-1.55-2.55-.29-5.24-1.28-5.24-5.68 0-1.26.45-2.28 1.19-3.09-.12-.29-.52-1.46.11-3.04 0 0 .97-.31 3.17 1.18a10.9 10.9 0 0 1 5.77 0c2.2-1.49 3.17-1.18 3.17-1.18.63 1.58.23 2.75.11 3.04.74.81 1.19 1.83 1.19 3.09 0 4.41-2.69 5.38-5.26 5.67.41.36.78 1.06.78 2.14v3.17c0 .31.21.67.8.56A11.5 11.5 0 0 0 12 .5z"/></svg>"##
}

/// THE ONE PLACE THE APPLE LOGO COMES FROM. REPLACE BEFORE SHIPPING.
///
/// Apple allows only its own artwork on a "Continue with Apple" button (Apple
/// Design Resources, the "logo for a button with text" files). That download
/// needs Apple's licence accepted by the account owner, so it is not in BD's
/// repository yet. Until it is, `placeholderPath` below is a stand-in drawing
/// of the logo, NOT Apple's artwork.
///
/// To swap it in, once BD's `sdk/brand-buttons/apple/` holds
/// `apple-logo-white.svg` and `apple-logo-black.svg`:
///   1. paste the whole `<svg>…</svg>` of `apple-logo-white.svg` into `white`,
///   2. paste the whole `<svg>…</svg>` of `apple-logo-black.svg` into `black`,
///   3. delete `placeholderPath` and `placeholder(fill:)`.
/// Nothing else changes: the stylesheet already shows the logo as tall as the
/// button with no padding of its own, as Apple's files expect (their built-in
/// side padding sets the gap to the title).
enum AppleLogoArtwork {
    /// On the black button (a light page).
    static let white = placeholder(fill: "#fff")
    /// On the white button (a dark page).
    static let black = placeholder(fill: "#000")

    /// A stand-in, to be deleted with `placeholderPath`. Its box is padded the
    /// way Apple's file is: as tall as the button, the logo about 45% of that.
    private static func placeholder(fill: String) -> String {
        "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"-2.7 -7.45 28 39.6\" width=\"31.11\" height=\"44\"><path fill=\"\(fill)\" d=\"\(placeholderPath)\"/></svg>"
    }

    private static let placeholderPath = "M16.37 12.6c-.02-2.2 1.8-3.26 1.88-3.31-1.03-1.5-2.62-1.7-3.18-1.73-1.35-.14-2.64.8-3.33.8-.69 0-1.74-.78-2.87-.76-1.47.02-2.83.86-3.59 2.18-1.53 2.66-.39 6.6 1.1 8.75.73 1.05 1.6 2.24 2.73 2.2 1.1-.05 1.51-.71 2.84-.71 1.32 0 1.7.71 2.86.69 1.18-.02 1.93-1.07 2.65-2.13.84-1.22 1.18-2.4 1.2-2.46-.03-.01-2.3-.88-2.32-3.5zM14.2 6.13c.6-.73 1.01-1.75.9-2.76-.87.04-1.92.58-2.54 1.3-.56.64-1.05 1.67-.92 2.66.97.08 1.96-.49 2.56-1.2z"
}
