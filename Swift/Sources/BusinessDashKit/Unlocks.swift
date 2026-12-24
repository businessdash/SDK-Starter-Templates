import Foundation

/// What a customer has unlocked for good, and whether a product would give
/// them nothing new.
///
/// A business names its unlocks (`plus`, `games`, …) and lists the products
/// that open each. A bundle is a product listed under several. Both functions
/// read the raw answers of the generated calls, leniently: a field that is
/// missing or the wrong shape reads as empty, never as an error.
///
/// ```swift
/// let api = client.api(sessionToken: session.token)
/// let catalog = try await api.storefront.getUnlockCatalog()
/// let mine = try await api.customerPortal.getUnlocks()
/// if Unlocks.alreadyUnlocked(productID: id, catalog: catalog, customerUnlocks: mine) {
///     // show "Unlocked" in place of the buy button
/// }
/// ```
///
/// The same rule as the server's, which refuses such a checkout with the code
/// `already_unlocked`.
public enum Unlocks {
    /// The unlock names the customer has unlocked for good by buying a product
    /// (`unlocked` in the `customer-portal/unlocks` answer). Not what a plan or
    /// a free trial opens, which ends. Empty when the answer has no such list,
    /// as from a server that doesn't send it yet.
    public static func unlockedForGood(_ customerUnlocks: JSONValue) -> [String] {
        (customerUnlocks["unlocked"]?.arrayValue ?? []).compactMap(\.stringValue).filter { !$0.isEmpty }
    }

    /// Whether buying a product would give the customer nothing they haven't
    /// already unlocked for good: they bought it, or everything it opens came
    /// with something else they bought (a bundle that includes it).
    ///
    /// True when at least one unlock in the catalog (`unlocks/catalog`) lists
    /// the product and the customer has unlocked every unlock that lists it.
    /// A product no unlock lists is never already unlocked: it may be bought
    /// again (a gift card, a shirt).
    public static func alreadyUnlocked(productID: String, catalog: JSONValue, customerUnlocks: JSONValue) -> Bool {
        let unlocked = Set(unlockedForGood(customerUnlocks))
        guard !unlocked.isEmpty else { return false }
        let opens = (catalog["unlocks"]?.arrayValue ?? []).filter { unlock in
            (unlock["products"]?.arrayValue ?? []).contains { $0["id"]?.stringValue == productID }
        }
        guard !opens.isEmpty else { return false }
        return opens.allSatisfy { unlock in
            guard let name = unlock["name"]?.stringValue else { return false }
            return unlocked.contains(name)
        }
    }
}
