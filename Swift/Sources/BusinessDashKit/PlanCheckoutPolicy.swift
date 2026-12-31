import Foundation

/// Whether this copy of the app may send a customer to web checkout for a plan.
///
/// A plan for something used inside the app is a digital purchase, and the app
/// stores have rules about those:
///
/// * A Mac app you hand out yourself: web checkout is fine.
/// * An App Store copy in the United States: web checkout is allowed.
/// * An App Store copy anywhere else: Apple generally wants its own In-App
///   Purchase. `bd add apple-billing` adds it and sets `BD_PLAN_CHECKOUT` to
///   `apple`. Without it the app shows no prices and no link; customers who
///   already have a plan can still sign in to it.
///
/// Store rules change. Read Apple's App Review Guidelines (3.1) before you
/// submit. `BD_PLAN_CHECKOUT` in BdStarter.xcconfig overrides this: `browser`
/// always opens web checkout, and `off` sells nothing. With `apple` an App Store
/// copy sells through Apple, or on web checkout where BusinessDash says so. A Mac
/// app you hand out yourself can't use Apple's, and keeps web checkout.
public enum PlanCheckoutPolicy: Sendable, Equatable {
    case browser
    case apple
    case off

    /// - Parameters:
    ///   - setting: `BD_PLAN_CHECKOUT`; anything but `browser`, `apple` or `off` means decide here.
    ///   - isFromAppStore: False for a Mac app handed out directly.
    ///   - storeCountry: The App Store country as StoreKit gives it: "USA".
    public static func decide(setting: String?, isFromAppStore: Bool, storeCountry: String?) -> PlanCheckoutPolicy {
        switch setting?.trimmingCharacters(in: .whitespaces).lowercased() {
        case "browser": .browser
        case "apple": isFromAppStore ? .apple : .browser
        case "off": .off
        default: !isFromAppStore || storeCountry == "USA" ? .browser : .off
        }
    }
}
