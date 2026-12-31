namespace BusinessDash.Forms;

/// <summary>
/// One unit of a measurement category, e.g. <c>ft</c> in length.
/// <paramref name="Factor"/> converts to the category's base unit
/// (<c>value * factor</c>). A category with an offset (temperature) converts by
/// formula instead.
/// </summary>
public sealed record BdUnit(string Symbol, double Factor);

/// <summary>A measurement category (length, mass, temperature, …) and its units.</summary>
public sealed record BdUnitCategory(string Key, string Label, string BaseUnit, bool IsAffine, IReadOnlyList<BdUnit> Units)
{
    /// <summary>Does this category offer this unit?</summary>
    public bool Contains(string unit) => Unit(unit) is not null;

    internal BdUnit? Unit(string symbol) => Units.FirstOrDefault(unit => unit.Symbol == symbol);
}

/// <summary>
/// Measurement conversion: the same table and arithmetic as forms-core's
/// <c>units.ts</c> (the table itself is generated from it).
/// </summary>
public static class BdUnits
{
    public static IReadOnlyList<BdUnitCategory> Categories => FormsData.UnitCategories;

    public static BdUnitCategory? Category(string? key) =>
        key is null ? null : FormsData.UnitCategories.FirstOrDefault(category => category.Key == key);

    public static double? ConvertToBase(double value, string unit, BdUnitCategory category)
    {
        if (category.Unit(unit) is not { } u) return null;
        if (!category.IsAffine) return value * u.Factor;
        return unit switch
        {
            "°C" => value,
            "°F" => (value - 32) * (5.0 / 9.0),
            "K" => value - 273.15,
            _ => null,
        };
    }

    public static double? ConvertFromBase(double value, string unit, BdUnitCategory category)
    {
        if (category.Unit(unit) is not { } u) return null;
        if (!category.IsAffine) return value / u.Factor;
        return unit switch
        {
            "°C" => value,
            "°F" => value * (9.0 / 5.0) + 32,
            "K" => value + 273.15,
            _ => null,
        };
    }

    /// <summary>
    /// A friendly restatement: 1500 m → "1.5 km". Picks the largest unit the
    /// value reaches, rounded to 4 places.
    /// </summary>
    public static string Format(double? value, string unit, BdUnitCategory category)
    {
        if (value is not { } v || double.IsNaN(v)) return "";
        static string Tidy(double n) => BdJS.String(BdJS.Number(BdJS.ToFixed(n, 4)));
        if (category.IsAffine || ConvertToBase(v, unit, category) is not { } inBase) return $"{Tidy(v)} {unit}";
        var ordered = category.Units.OrderByDescending(u => u.Factor).ToList();
        var fits = ordered.FirstOrDefault(u => Math.Abs(inBase) >= u.Factor) ?? ordered[^1];
        return $"{Tidy(inBase / fits.Factor)} {fits.Symbol}";
    }
}
