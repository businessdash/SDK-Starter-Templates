using System.Globalization;
using BusinessDash.SignIn;

namespace BusinessDash.Forms;

/// <summary>A color field's value: <c>#RRGGBB</c>, uppercase, as BD stores colors.</summary>
internal static class BdHex
{
    /// <summary>Reads <c>#RRGGBB</c> and <c>#RGB</c>, with or without the <c>#</c>.</summary>
    internal static BdColor? Parse(string typed)
    {
        var text = BdJS.Trim(typed);
        return BdColor.Parse(text.StartsWith('#') ? text : "#" + text);
    }

    internal static string Text(BdColor color) => string.Create(CultureInfo.InvariantCulture, $"#{color.R:X2}{color.G:X2}{color.B:X2}");
}
