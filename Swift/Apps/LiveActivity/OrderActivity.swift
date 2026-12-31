import ActivityKit
import Foundation

/// What the order's Live Activity shows. The app starts it and the widget
/// extension draws it, so this file belongs to both.
struct OrderAttributes: ActivityAttributes {
    struct ContentState: Codable, Hashable {
        var stage: OrderStage
    }

    let placedAt: Date
}

enum OrderStage: String, Codable, Hashable, CaseIterable {
    case placed, preparing, onTheWay, delivered

    var title: String {
        switch self {
        case .placed: "Order placed"
        case .preparing: "Getting it ready"
        case .onTheWay: "On the way"
        case .delivered: "Delivered"
        }
    }

    var symbol: String {
        switch self {
        case .placed: "checkmark.circle.fill"
        case .preparing: "shippingbox.fill"
        case .onTheWay: "truck.box.fill"
        case .delivered: "house.fill"
        }
    }

    /// How far along, from 0 to 1.
    var progress: Double {
        let all = Self.allCases
        let index = all.firstIndex(of: self) ?? 0
        return Double(index + 1) / Double(all.count)
    }
}

/// Starts, moves along and ends the order's Live Activity.
///
/// The app can do that while it's running. To move an order along while it
/// isn't, your own server sends an ActivityKit push; see Apple's "Starting and
/// updating Live Activities with ActivityKit push notifications".
@MainActor
enum OrderActivity {
    /// bdstarter://checkout/success, where Stripe returns after payment.
    static func isPaidOrder(_ url: URL) -> Bool {
        url.scheme == "bdstarter" && url.host() == "checkout" && url.path() == "/success"
    }

    /// Does nothing when the customer has turned Live Activities off.
    static func start() {
        guard ActivityAuthorizationInfo().areActivitiesEnabled else { return }
        _ = try? Activity.request(
            attributes: OrderAttributes(placedAt: .now),
            content: content(.placed)
        )
    }

    static func move(to stage: OrderStage) async {
        for activity in Activity<OrderAttributes>.activities {
            if stage == .delivered {
                await activity.end(content(stage), dismissalPolicy: .after(.now + 15 * 60))
            } else {
                await activity.update(content(stage))
            }
        }
    }

    private static func content(_ stage: OrderStage) -> ActivityContent<OrderAttributes.ContentState> {
        // iOS ends an activity after eight hours; past four, it's marked stale.
        ActivityContent(state: .init(stage: stage), staleDate: .now + 4 * 60 * 60)
    }
}
