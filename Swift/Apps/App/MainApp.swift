import BdStarterApp
import SwiftUI

/// The app itself. Every screen comes from `BdStarterApp`, in Sources/.
@main
struct MainApp: App {
    @State private var bd = BdEnvironment()

    var body: some Scene {
        WindowGroup {
            BdRootView()
                .environment(bd)
                .task { await bd.bootstrap() }
                // [app:live-activity]
                #if os(iOS)
                // Stripe sends the customer back here once they've paid.
                .onOpenURL { url in
                    if OrderActivity.isPaidOrder(url) { OrderActivity.start() }
                }
                #endif
                // [/app:live-activity]
        }
        #if os(macOS)
        .defaultSize(width: 1080, height: 760)
        #endif
    }
}
