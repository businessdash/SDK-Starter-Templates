package app.bd

import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive

/**
 * What a customer has unlocked for good, read from the answers of
 * `getUnlockCatalog()` (`unlocks/catalog`) and `getUnlocks()`
 * (`customer-portal/unlocks`). Pure: it asks the server nothing.
 *
 * A business names its unlocks ("plus", "games") and lists the products that
 * open each. A bundle is a product listed under several. The rule is the
 * server's, which refuses such a checkout with `already_unlocked`; the web
 * starters and the other kits answer the same way.
 */
public object Unlocks {
    /**
     * The names of the unlocks the customer has unlocked for good, by buying
     * a product that opens them (not by a plan or a free trial, which end).
     * Empty when the answer has no `unlocked` (an older server, or nobody
     * signed in).
     */
    public fun unlocked(unlocks: JsonElement?): List<String> =
        ((unlocks as? JsonObject)?.get("unlocked") as? JsonArray).orEmpty().mapNotNull(::name)

    /**
     * Whether buying a product would give the customer nothing new: at least
     * one unlock in the catalog lists it, and every unlock that lists it is
     * one they have unlocked for good. So a product they bought is already
     * unlocked, and so is one that came with a bundle they bought; a bundle
     * can still be bought while one of its unlocks is missing.
     *
     * A product no unlock lists is never already unlocked: it may be bought
     * again (a gift card, a shirt). Hide its "buy" only when this is true.
     */
    public fun alreadyUnlocked(productId: String, catalog: JsonElement?, unlocks: JsonElement?): Boolean {
        val entries = ((catalog as? JsonObject)?.get("unlocks") as? JsonArray).orEmpty().filterIsInstance<JsonObject>()
        val opens = entries.filter { entry ->
            (entry["products"] as? JsonArray).orEmpty().any { name((it as? JsonObject)?.get("id")) == productId }
        }
        if (opens.isEmpty()) return false
        val held = unlocked(unlocks).toSet()
        return opens.all { name(it["name"]) in held }
    }

    private fun name(value: JsonElement?): String? =
        (value as? JsonPrimitive)?.takeIf { it.isString }?.content?.takeIf { it.isNotEmpty() }
}
