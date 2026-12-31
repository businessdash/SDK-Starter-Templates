using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace BusinessDash.Forms;

/// <summary>
/// An author's JavaScript pattern as a .NET one. The two languages share most
/// of their syntax, but <c>$</c>, <c>.</c>, <c>\d</c>, <c>\w</c>, <c>\s</c>
/// and <c>\b</c> each match something slightly different, so those are
/// spelled out rather than left to .NET's meaning.
/// </summary>
internal static class BdFormRegex
{
    // A pattern that backtracks forever gives up here, and the answer passes.
    // Short, because this runs while someone types.
    private static readonly TimeSpan Patience = TimeSpan.FromMilliseconds(100);

    private const string Word = "a-zA-Z0-9_";
    private const string Break = @"\n\r\u2028\u2029";
    private const string Edge = $"(?:(?<=[{Word}])(?![{Word}])|(?<![{Word}])(?=[{Word}]))";
    private const string NoEdge = $"(?:(?<=[{Word}])(?=[{Word}])|(?<![{Word}])(?![{Word}]))";

    /// <summary>Null when the pattern isn't valid.</summary>
    internal static Regex? Compile(string source, string flags)
    {
        if (flags.Distinct().Count() != flags.Length || (flags.Contains('u') && flags.Contains('v'))) return null;
        var options = RegexOptions.CultureInvariant;
        if (flags.Contains('i')) options |= RegexOptions.IgnoreCase;
        try
        {
            if (Translate(source, flags) is not { } pattern) return null;
            try
            {
                // Takes time in proportion to the text whatever the pattern, so
                // no author's pattern can freeze the app. It finds a match
                // exactly when the other engine does.
                return new Regex(pattern, options | RegexOptions.NonBacktracking, Patience);
            }
            catch (NotSupportedException)
            {
                // Lookarounds and backreferences need the engine that backtracks.
                return new Regex(pattern, options, Patience);
            }
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Does the text match anywhere? A pattern that never finishes counts as a match.</summary>
    internal static bool Test(Regex regex, string text)
    {
        try
        {
            return regex.IsMatch(text);
        }
        catch (RegexMatchTimeoutException)
        {
            return true;
        }
    }

    private static string? Translate(string source, string flags)
    {
        var unicode = flags.Contains('u') || flags.Contains('v');
        var dot = flags.Contains('s') ? @"[\s\S]" : $"[^{Break}]";
        var end = flags.Contains('m') ? $"(?=[{Break}]|\\z)" : @"\z";
        var start = flags.Contains('m') ? $"(?<=[{Break}]|\\A)" : @"\A";
        var text = new StringBuilder();
        var inClass = false;
        for (var i = 0; i < source.Length; i++)
        {
            var c = source[i];
            if (c == '\\')
            {
                if (++i >= source.Length) return null;
                i = Escape(source, i, inClass, unicode, text);
            }
            else if (inClass)
            {
                if (c == ']') inClass = false;
                // .NET reads `-[…]` in a class as "except"; JS reads it as a character.
                text.Append(c == '[' ? @"\[" : c.ToString());
            }
            else if (c == '[')
            {
                var rest = source.AsSpan(i + 1);
                if (rest.StartsWith("^]"))
                {
                    text.Append(@"[\s\S]");
                    i += 2;
                }
                else if (rest.StartsWith("]"))
                {
                    text.Append("(?!)");
                    i++;
                }
                else
                {
                    inClass = true;
                    text.Append('[');
                    if (rest.StartsWith("^"))
                    {
                        text.Append('^');
                        i++;
                    }
                }
            }
            else if (c == '(' && i + 1 < source.Length && source[i + 1] == '?')
            {
                // Only the groups JS has: .NET's own kinds aren't valid there.
                if (i + 2 >= source.Length || source[i + 2] is not (':' or '=' or '!' or '<')) return null;
                text.Append(c);
            }
            else
            {
                text.Append(c switch { '.' => dot, '$' => end, '^' => start, _ => c.ToString() });
            }
        }

        return inClass ? null : text.ToString();
    }

    /// <summary>One escape, starting at the character after the backslash. Returns where it ends.</summary>
    private static int Escape(string source, int i, bool inClass, bool unicode, StringBuilder text)
    {
        var c = source[i];
        string Set(string body) => inClass ? body : $"[{body}]";
        switch (c)
        {
            case 'd': text.Append(Set("0-9")); break;
            case 'w': text.Append(Set(Word)); break;
            case 's': text.Append(Set(BdJS.WsClass)); break;
            case 'D' when !inClass: text.Append("[^0-9]"); break;
            case 'W' when !inClass: text.Append($"[^{Word}]"); break;
            case 'S' when !inClass: text.Append($"[^{BdJS.WsClass}]"); break;
            case 'D' or 'W' or 'S': text.Append('\\').Append(c); break;
            case 'b': text.Append(inClass ? @"\u0008" : Edge); break;
            case 'B' when !inClass: text.Append(NoEdge); break;
            case 'f' or 'n' or 'r' or 't' or 'v': text.Append('\\').Append(c); break;
            case 'k' when !inClass: text.Append(@"\k"); break;
            case 'p' or 'P' when unicode: text.Append('\\').Append(c); break;
            case 'u' when unicode && source.AsSpan(i + 1).StartsWith("{"):
                var close = source.IndexOf('}', i);
                if (close < 0
                    || !int.TryParse(source.AsSpan(i + 2, close - i - 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var point)
                    || point is < 0 or > 0x10FFFF or (>= 0xD800 and <= 0xDFFF))
                {
                    throw new ArgumentException("Not a code point.");
                }

                var character = Regex.Escape(char.ConvertFromUtf32(point));
                text.Append(inClass ? character : $"(?:{character})");
                return close;
            case 'x' when Hex(source, i + 1, 2): text.Append(@"\x"); break;
            case 'u' when Hex(source, i + 1, 4): text.Append(@"\u"); break;
            case '0' when i + 1 >= source.Length || !char.IsAsciiDigit(source[i + 1]): text.Append(@"\u0000"); break;
            // Any other letter stands for itself in JS; in .NET some mean something.
            case >= 'a' and <= 'z' or >= 'A' and <= 'Z': text.Append(c); break;
            default: text.Append('\\').Append(c); break;
        }

        return i;
    }

    private static bool Hex(string source, int at, int count) =>
        at + count <= source.Length && source.AsSpan(at, count).IndexOfAnyExcept("0123456789abcdefABCDEF") < 0;
}
