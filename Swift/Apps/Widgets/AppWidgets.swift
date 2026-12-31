import SwiftUI
import WidgetKit

/// Everything this extension offers.
@main
struct AppWidgets: WidgetBundle {
    var body: some Widget {
        // [app:widget]
        ShopWidget()
        // [/app:widget]
        // [app:live-activity]
        OrderLiveActivity()
        // [/app:live-activity]
    }
}
