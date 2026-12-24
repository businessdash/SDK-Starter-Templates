/// What a customer has unlocked for good, and which products would give them
/// nothing new. Pure: it reads the maps `getUnlockCatalog()` and
/// `getUnlocks()` answer, and never throws on a shape it doesn't expect.
///
/// A business names its unlocks (`plus`, `games`…) and lists the products
/// that open each. A bundle is a product listed under several.
library;

class Unlocks {
  const Unlocks._();

  /// The unlock names the customer has unlocked for good by buying
  /// (`unlocked` in the `customer-portal/unlocks` answer), not what a plan or
  /// a trial opens for now. Empty when [unlocks] is null or an older server
  /// doesn't send the list.
  static List<String> unlocked(Map<String, dynamic>? unlocks) {
    final names = unlocks?['unlocked'];
    return names is List
        ? names.whereType<String>().toList()
        : const <String>[];
  }

  /// Whether buying a product would give the customer nothing they haven't
  /// already unlocked for good: at least one unlock in the catalog
  /// (`unlocks/catalog`) lists it, and every unlock that lists it is one
  /// they've unlocked. So a product that came in a bundle they bought is
  /// already unlocked, and a bundle is not until all it opens is.
  ///
  /// A product no unlock lists is never already unlocked: it may be bought
  /// again (a gift card, a shirt). Checkout refuses an already unlocked
  /// product with `already_unlocked`; hide its buy button with this.
  static bool alreadyUnlocked(
    Map<String, dynamic>? catalog,
    Map<String, dynamic>? unlocks,
    String productId,
  ) {
    final held = unlocked(unlocks).toSet();
    final entries = catalog?['unlocks'];
    if (entries is! List) return false;
    var listed = false;
    for (final entry in entries) {
      if (entry is! Map) continue;
      final products = entry['products'];
      if (products is! List) continue;
      if (!products
          .any((product) => product is Map && product['id'] == productId)) {
        continue;
      }
      listed = true;
      if (!held.contains(entry['name'])) return false;
    }
    return listed;
  }
}
