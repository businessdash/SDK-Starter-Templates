using System.Text.Json;

namespace BusinessDash;

/// <summary>
/// What a customer has unlocked for good, read from the answers of
/// <c>GetUnlockCatalogAsync</c> (<c>unlocks/catalog</c>) and
/// <c>GetUnlocksAsync</c> (<c>customer-portal/unlocks</c>). It asks the server
/// nothing.
/// </summary>
/// <remarks>
/// A business names its unlocks ("plus", "games") and lists the products that
/// open each. A bundle is a product listed under several. The rule is the
/// server's, which refuses such a checkout with <c>already_unlocked</c>.
/// </remarks>
public static class Unlocks
{
    /// <summary>
    /// The unlocks the customer has for good, by buying a product that opens them
    /// (not by a plan or a free trial, which end). Empty when the answer has no
    /// <c>unlocked</c>: an older server, or nobody signed in.
    /// </summary>
    public static IReadOnlyList<string> Unlocked(JsonElement? unlocks) =>
        [.. unlocks.At("unlocked").Items().Select(name => name.Text()).OfType<string>()];

    /// <summary>
    /// Whether buying a product would give the customer nothing new: at least one
    /// unlock lists it, and they have every unlock that lists it for good. A
    /// bundle can still be bought while one of its unlocks is missing, and a
    /// product no unlock lists (a gift card, a shirt) can always be bought again.
    /// Hide its "buy" only when this is true.
    /// </summary>
    public static bool AlreadyUnlocked(string productId, JsonElement? catalog, JsonElement? unlocks)
    {
        var opens = catalog.At("unlocks").Items()
            .Where(entry => entry.At("products").Items().Any(product => product.Text("id") == productId))
            .ToList();
        if (opens.Count == 0) return false;
        var held = Unlocked(unlocks).ToHashSet();
        return opens.All(entry => entry.Text("name") is { } name && held.Contains(name));
    }
}
