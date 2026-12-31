using BusinessDash.Forms;

namespace BusinessDash.Sdk.Tests.Forms;

/// <summary>Reads the answers the TypeScript engine gave, and compares ours with them.</summary>
internal static class Parity
{
    internal static BdJson Load(string file) =>
        BdJson.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, file)));

    internal static IReadOnlyList<BdJson> Cases(BdJson fixtures, string key)
    {
        var cases = fixtures[key]?.ArrayValue;
        Assert.True(cases is { Count: > 0 }, $"no {key} cases");
        return cases!;
    }

    /// <summary>Undo the generator's <c>{ "$number": "NaN" }</c> tagging.</summary>
    internal static BdJson? Untag(BdJson? value) => value switch
    {
        BdJson.Obj when value["$number"]?.StringValue is { } tag => BdJson.Of(tag switch
        {
            "NaN" => double.NaN,
            "Infinity" => double.PositiveInfinity,
            _ => double.NegativeInfinity,
        }),
        BdJson.Obj o => BdJson.Object(o.Fields.Select(pair => (pair.Key, Untag(pair.Value)!))),
        BdJson.Arr a => BdJson.List(a.Items.Select(item => Untag(item)!)),
        _ => value,
    };

    /// <summary>
    /// JSON equality with float tolerance (libm can differ in the last digit),
    /// where a missing value and null are the same.
    /// </summary>
    internal static bool Same(BdJson? a, BdJson? b, double tolerance = 1e-12)
    {
        switch (a, b)
        {
            case (BdJson.Num x, BdJson.Num y):
                if (double.IsNaN(x.Value) || double.IsNaN(y.Value)) return double.IsNaN(x.Value) && double.IsNaN(y.Value);
                return x.Value == y.Value
                    || Math.Abs(x.Value - y.Value) <= tolerance * Math.Max(Math.Abs(x.Value), Math.Abs(y.Value));
            case (BdJson.Arr x, BdJson.Arr y):
                return x.Items.Count == y.Items.Count && x.Items.Zip(y.Items).All(pair => Same(pair.First, pair.Second, tolerance));
            case (BdJson.Obj x, BdJson.Obj y):
                return x.Fields.Keys.Union(y.Fields.Keys).All(key => Same(x[key], y[key], tolerance));
            default:
                var (none, nothing) = (a is null || a.IsNull, b is null || b.IsNull);
                return none || nothing ? none && nothing : a == b;
        }
    }

    internal static string Show(BdJson? value) => value?.ToJsonString() ?? "(absent)";
}

/// <summary>
/// Collects every disagreement before failing, so one run shows the whole
/// picture rather than the first miss.
/// </summary>
internal sealed class Misses
{
    private readonly List<string> _lines = [];

    internal void Expect(bool ok, Func<string> what)
    {
        if (!ok) _lines.Add(what());
    }

    internal void Check() => Assert.True(_lines.Count == 0, $"{_lines.Count} mismatch(es)\n  {string.Join("\n  ", _lines)}");
}
