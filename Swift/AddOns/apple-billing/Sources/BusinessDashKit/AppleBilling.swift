/// Selling plans through Apple's In-App Purchase, added by
/// `bd add apple-billing`. `BD_PLAN_CHECKOUT = apple` turns it on.
///
/// BusinessDash says for each customer whether to sell through Apple or on web
/// checkout, by the country of their App Store.
///
/// Which product is which plan is set in BusinessDash, under Store > Plans >
/// Sell through Apple.
public enum AppleBilling {
    @MainActor
    public static func store() -> (any PlanStore)? { AppleBillingStore() }
}
