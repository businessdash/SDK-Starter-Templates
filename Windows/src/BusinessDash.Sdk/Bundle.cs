using System.Text.Json;

namespace BusinessDash;

/// <summary>
/// Reads by key path, for the two answers whose shape the business decides: the
/// <b>marketing bundle</b> (whatever <c>bd.config.ts</c> declared) and
/// <b>custom-database records</b>. Everything else has a model.
/// </summary>
public static class Bundle
{
    /// <summary>
    /// Walk a key path. Null for a missing key and for an empty string, because
    /// they mean the same to a screen: show the local fallback. An author who
    /// cleared a field wants the default back, not a blank heading.
    /// </summary>
    public static JsonElement? At(this JsonElement json, params ReadOnlySpan<string> keys)
    {
        var current = json;
        foreach (var key in keys)
        {
            if (current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(key, out current)) return null;
        }

        return current.ValueKind switch
        {
            JsonValueKind.Null or JsonValueKind.Undefined => null,
            JsonValueKind.String when current.ValueEquals("") => null,
            _ => current,
        };
    }

    public static JsonElement? At(this JsonElement? json, params ReadOnlySpan<string> keys) =>
        json is { } value ? value.At(keys) : null;

    /// <summary><c>bundle.Text("sections", "hero", "data", "headline") ?? "A business, in a box."</c></summary>
    public static string? Text(this JsonElement json, params ReadOnlySpan<string> keys) =>
        json.At(keys) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;

    public static string? Text(this JsonElement? json, params ReadOnlySpan<string> keys) =>
        json is { } value ? value.Text(keys) : null;

    /// <summary>
    /// A relation on a custom-database record is either a link object with an
    /// <c>id</c> or a bare id, depending on how the table was declared.
    /// </summary>
    public static string? RelationId(this JsonElement json, string key) =>
        json.At(key) switch
        {
            { ValueKind: JsonValueKind.Object } link => link.Text("id"),
            { ValueKind: JsonValueKind.String } id => id.GetString(),
            _ => null,
        };

    /// <summary>The items of a list, or none when it isn't one.</summary>
    internal static IEnumerable<JsonElement> Items(this JsonElement? json) =>
        json is { ValueKind: JsonValueKind.Array } list ? list.EnumerateArray() : [];

    internal static bool Flag(this JsonElement? json, params ReadOnlySpan<string> keys) =>
        json.At(keys) is { ValueKind: JsonValueKind.True };
}
