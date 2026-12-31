import SwiftUI

// How the screens fit a small phone, an iPad and a resized Mac window.

extension View {
    /// Keeps a scrolling page's text a readable width, in the middle of a wide screen.
    func readablePage(_ width: CGFloat = 760) -> some View {
        frame(maxWidth: width).frame(maxWidth: .infinity)
    }

    /// The same for a `List`. The whole width still scrolls on iPhone and
    /// iPad; a Mac list ignores content margins, so there it's narrower itself.
    @ViewBuilder func readableList(_ width: CGFloat = 760) -> some View {
        #if os(macOS)
        // One point below the title bar, or the bar is shaded over the list only.
        readablePage(width).padding(.top, 1)
        #else
        modifier(ReadableList(readable: width))
        #endif
    }

    /// Room for a finger: 44 points tall once a bordered button adds its padding.
    @ViewBuilder func touchSized() -> some View {
        #if os(macOS)
        self
        #else
        frame(minWidth: 20, minHeight: 30)
        #endif
    }

    /// The same for a button with no border around it.
    @ViewBuilder func touchTall() -> some View {
        #if os(macOS)
        self
        #else
        frame(minWidth: 44, minHeight: 44, alignment: .leading).contentShape(.rect)
        #endif
    }

    /// A sheet on the Mac takes the size its content asks for.
    @ViewBuilder func sheetSize() -> some View {
        #if os(macOS)
        frame(minWidth: 400, idealWidth: 460, minHeight: 360, idealHeight: 460)
        #else
        self
        #endif
    }
}

#if !os(macOS)
private struct ReadableList: ViewModifier {
    let readable: CGFloat
    /// 0 keeps the system's own margins.
    @State private var margin: CGFloat = 0

    func body(content: Content) -> some View {
        content
            .contentMargins(.horizontal, margin > 0 ? margin : nil, for: .scrollContent)
            .onGeometryChange(for: CGFloat.self) { proxy in
                // These margins start at the screen's edge, so the notch's inset counts.
                let insets = proxy.safeAreaInsets
                let spare = (proxy.size.width + insets.leading + insets.trailing - readable) / 2
                return spare > max(insets.leading, insets.trailing) + 20 ? spare : 0
            } action: { margin = $0 }
    }
}
#endif
