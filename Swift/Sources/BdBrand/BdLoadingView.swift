import BusinessDashKit
import SwiftUI

/// The loading screen: the business's own logo, with a spinner if it takes
/// more than a moment.
///
/// It opens in the same place and color as the launch screen, so one runs into
/// the other. The logo is the last one the dashboard showed, kept on the
/// device; before there is one, it's the picture the launch screen used.
///
/// ```swift
/// ContentView()
///     .bdLoading(!ready, client: client)
/// ```
public struct BdLoadingView: View {
    private let client: BdClient?
    @State private var isSlow = false

    public init(client: BdClient?) {
        self.client = client
    }

    public var body: some View {
        ZStack {
            // Both come from the app's asset catalog, where the launch screen
            // reads them too. An app without them gets its accent color's bag.
            Rectangle().fill(Self.background).ignoresSafeArea()
            BdLogo(.app, client: client) { Self.placeholder }
                .frame(width: Self.side, height: Self.side)
                .clipShape(.rect(cornerRadius: Self.side * 0.22))
                .accessibilityHidden(true)
            ProgressView()
                .opacity(isSlow ? 1 : 0)
                .offset(y: Self.side * 0.5 + 36)
        }
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(Text("Loading"))
        .task {
            // A spinner that flashes by is worse than none.
            try? await Task.sleep(for: .milliseconds(600))
            withAnimation { isSlow = true }
        }
    }

    #if os(watchOS)
    private static let side: CGFloat = 56
    #elseif os(tvOS)
    private static let side: CGFloat = 240
    #else
    private static let side: CGFloat = 120
    #endif

    private static var hasImage: Bool {
        #if os(macOS)
        NSImage(named: "LaunchLogo") != nil
        #else
        UIImage(named: "LaunchLogo") != nil
        #endif
    }

    private static var background: AnyShapeStyle {
        #if os(watchOS)
        AnyShapeStyle(.black)
        #else
        hasImage ? AnyShapeStyle(Color("LaunchBackground")) : AnyShapeStyle(.background)
        #endif
    }

    @ViewBuilder private static var placeholder: some View {
        if hasImage {
            Image("LaunchLogo").resizable().scaledToFit()
        } else {
            Image(systemName: "bag.fill").resizable().scaledToFit().padding(side * 0.2).foregroundStyle(.tint)
        }
    }
}

extension View {
    /// Covers this with the loading screen until it's ready.
    ///
    /// - Parameter limit: the longest it stays, so a slow connection never
    ///   keeps someone out of an app that works without one.
    public func bdLoading(_ isLoading: Bool, client: BdClient?, limit: Duration = .seconds(4)) -> some View {
        modifier(BdLoadingCover(isLoading: isLoading, client: client, limit: limit))
    }
}

private struct BdLoadingCover: ViewModifier {
    let isLoading: Bool
    let client: BdClient?
    let limit: Duration
    @State private var waitedEnough = false

    private var covered: Bool { isLoading && !waitedEnough }

    func body(content: Content) -> some View {
        content
            .accessibilityHidden(covered)
            .overlay {
                if covered { BdLoadingView(client: client).transition(.opacity) }
            }
            .animation(.easeOut(duration: 0.25), value: covered)
            .task {
                try? await Task.sleep(for: limit)
                waitedEnough = true
            }
    }
}
