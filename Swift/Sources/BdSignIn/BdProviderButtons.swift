//
//  BdProviderButtons.swift
//
//  The "Continue with Apple / Google / Discord" buttons, each drawn to its
//  owner's rules for a sign-in button. A brand's button is the brand's, not
//  the app's: its colours, logo and wording are not themed.
//
//  Apple   — Human Interface Guidelines, "Sign in with Apple". The button is
//            Apple's own control (`ASAuthorizationAppleIDButton`), so the
//            logo, title, proportions and translation are Apple's. Black on a
//            light screen, white on a dark one. No smaller than the others.
//  Google  — "Sign in with Google" branding guidelines. Light: white fill,
//            #747775 1pt inside stroke, #1F1F1F title. Dark: #131314 fill,
//            #8E918F stroke, #E3E3E3 title. The standard colour "G" at its
//            own size (20pt), never recoloured. Google Sans Medium 14/20.
//            iOS spacing: 16 before the G, 12 between G and title, 16 after.
//  Discord — discord.com/branding. The white symbol, unaltered, on Blurple
//            (#5865F2), beside the word "Discord" so the brand is named.
//
//  Every button is 44pt tall: Apple's recommended height, and the height of
//  Google's own iOS button, so nothing is scaled.
//
//  The rules, numbers and artwork come from BD's `sdk/brand-buttons`. The
//  artwork is this package's resource (`Resources/`): the Google "G" and the
//  Discord symbol in `BdProviderButtons.xcassets`, Google Sans Medium and its
//  licence in `Resources/Fonts`. All of it is read from `Bundle.module`.
//

import AuthenticationServices
import CoreText
import SwiftUI

/// The height every provider button shares.
let bdProviderButtonHeight: CGFloat = 44
let bdProviderButtonRadius: CGFloat = 12

// MARK: Apple

/// Apple's own "Continue with Apple" button, for a sign-in that goes through
/// a web page instead of the phone's sheet. It looks exactly like the sheet's
/// button because it is the same control; only what a tap does differs.
struct BdAppleLinkButton: View {
    var signUp = false
    var dark: Bool
    var action: () -> Void

    var body: some View {
        // The style is fixed when Apple's control is made, so a change of
        // light/dark or wording makes a new one.
        AppleControl(signUp: signUp, dark: dark, action: action)
            .id("\(signUp)-\(dark)")
    }
}

#if canImport(UIKit)
private typealias BdPlatformViewRepresentable = UIViewRepresentable
#else
private typealias BdPlatformViewRepresentable = NSViewRepresentable
#endif

private struct AppleControl: BdPlatformViewRepresentable {
    var signUp: Bool
    var dark: Bool
    var action: () -> Void

    func makeCoordinator() -> Coordinator { Coordinator(action: action) }

    private func make(_ coordinator: Coordinator) -> ASAuthorizationAppleIDButton {
        let button = ASAuthorizationAppleIDButton(
            authorizationButtonType: signUp ? .signUp : .continue,
            authorizationButtonStyle: dark ? .white : .black
        )
        button.cornerRadius = bdProviderButtonRadius
        #if canImport(UIKit)
        button.addTarget(coordinator, action: #selector(Coordinator.tapped), for: .touchUpInside)
        #else
        button.target = coordinator
        button.action = #selector(Coordinator.tapped)
        #endif
        return button
    }

    #if canImport(UIKit)
    func makeUIView(context: Context) -> ASAuthorizationAppleIDButton { make(context.coordinator) }
    func updateUIView(_ view: ASAuthorizationAppleIDButton, context: Context) { context.coordinator.action = action }
    #else
    func makeNSView(context: Context) -> ASAuthorizationAppleIDButton { make(context.coordinator) }
    func updateNSView(_ view: ASAuthorizationAppleIDButton, context: Context) { context.coordinator.action = action }
    #endif

    final class Coordinator: NSObject {
        var action: () -> Void
        init(action: @escaping () -> Void) { self.action = action }
        @objc func tapped() { action() }
    }
}

// MARK: Google

struct BdGoogleButton: View {
    var title: String
    var action: () -> Void
    @Environment(\.colorScheme) private var colorScheme

    private var dark: Bool { colorScheme == .dark }
    private var fill: Color { dark ? Color(red: 0x13 / 255, green: 0x13 / 255, blue: 0x14 / 255) : .white }
    private var stroke: Color {
        dark ? Color(red: 0x8E / 255, green: 0x91 / 255, blue: 0x8F / 255) : Color(red: 0x74 / 255, green: 0x77 / 255, blue: 0x75 / 255)
    }
    private var ink: Color {
        dark ? Color(red: 0xE3 / 255, green: 0xE3 / 255, blue: 0xE3 / 255) : Color(red: 0x1F / 255, green: 0x1F / 255, blue: 0x1F / 255)
    }

    var body: some View {
        Button(action: action) {
            HStack(spacing: 12) {
                // The G on the fill Google ships it on: white, or #131314 in the dark.
                Image("GoogleG", bundle: .module)
                    .resizable()
                    .interpolation(.high)
                    .frame(width: 20, height: 20)
                    .accessibilityHidden(true)
                Text(title)
                    .font(BdGoogleSans.medium(size: 14))
                    .foregroundStyle(ink)
                    .lineLimit(1)
                    .minimumScaleFactor(0.8)
            }
            .padding(.horizontal, 16)
            .frame(maxWidth: .infinity)
            .frame(height: bdProviderButtonHeight)
            .background(fill, in: RoundedRectangle(cornerRadius: bdProviderButtonRadius, style: .continuous))
            .overlay {
                RoundedRectangle(cornerRadius: bdProviderButtonRadius, style: .continuous)
                    .strokeBorder(stroke, lineWidth: 1)
            }
            .contentShape(RoundedRectangle(cornerRadius: bdProviderButtonRadius, style: .continuous))
        }
        .buttonStyle(BdBrandButtonStyle())
    }
}

/// Google Sans Medium, the font Google's sign-in button is set in. The file
/// (OFL, see GoogleSans-OFL.txt) is registered the first time it is asked for.
enum BdGoogleSans {
    /// The font's own name once registered, or nil when the file is missing
    /// (the title then falls back to the system font at medium weight).
    static let name: String? = {
        // The package's own bundle: the font ships with BdSignIn, not the app.
        guard let url = Bundle.module.url(forResource: "GoogleSans-Medium", withExtension: "ttf") else { return nil }
        CTFontManagerRegisterFontsForURL(url as CFURL, .process, nil)
        let found = CTFontManagerCreateFontDescriptorsFromURL(url as CFURL) as? [CTFontDescriptor]
        return found?.first.flatMap { CTFontDescriptorCopyAttribute($0, kCTFontNameAttribute) as? String }
    }()

    /// Fixed size on purpose: the button's proportions are Google's.
    static func medium(size: CGFloat) -> Font {
        name.map { Font.custom($0, fixedSize: size) } ?? .system(size: size, weight: .medium)
    }
}

// MARK: Discord

struct BdDiscordButton: View {
    var title: String
    var action: () -> Void

    /// Blurple, #5865F2.
    private let blurple = Color(red: 0x58 / 255, green: 0x65 / 255, blue: 0xF2 / 255)

    var body: some View {
        Button(action: action) {
            HStack(spacing: 12) {
                // 126.644 × 96 artwork, shown whole and in its own proportions.
                Image("DiscordSymbolWhite", bundle: .module)
                    .resizable()
                    .aspectRatio(126.644 / 96, contentMode: .fit)
                    .frame(height: 18)
                    .accessibilityHidden(true)
                Text(title)
                    .font(.system(size: 17, weight: .semibold))
                    .foregroundStyle(.white)
                    .lineLimit(1)
                    .minimumScaleFactor(0.8)
            }
            .padding(.horizontal, 16)
            .frame(maxWidth: .infinity)
            .frame(height: bdProviderButtonHeight)
            .background(blurple, in: RoundedRectangle(cornerRadius: bdProviderButtonRadius, style: .continuous))
            .contentShape(RoundedRectangle(cornerRadius: bdProviderButtonRadius, style: .continuous))
        }
        .buttonStyle(BdBrandButtonStyle())
    }
}

/// Pressed and disabled looks that leave the brand's colours alone.
private struct BdBrandButtonStyle: ButtonStyle {
    @Environment(\.isEnabled) private var isEnabled
    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .opacity(isEnabled ? (configuration.isPressed ? 0.7 : 1) : 0.5)
    }
}
