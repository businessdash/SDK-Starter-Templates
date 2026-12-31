using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;

namespace BusinessDash.Forms;

/// <summary>
/// BD's formula language, as used by <c>calculation</c> fields and business
/// functions: a port of forms-core's <c>formula.ts</c>.
/// </summary>
/// <remarks>
/// Values are numbers, strings, booleans and objects (<c>addr.city</c>). Errors
/// are values too: a formula that divides by zero produces a result with an
/// error message, never a crash, and the message text matches the TypeScript
/// engine so the same formula reports the same problem everywhere.
/// </remarks>
public static partial class BdFormula
{
    /// <summary>A value, or the message for what went wrong. One of the two is null.</summary>
    public sealed record Result(BdJson? Value, string? Error)
    {
        public bool Ok => Error is null;
    }

    /// <summary>A business function callable from a formula by its upper-cased slug.</summary>
    public sealed class UserFunction
    {
        internal UserFunction(IReadOnlyList<string> parameters, Node body)
        {
            Parameters = parameters;
            Body = body;
        }

        internal IReadOnlyList<string> Parameters { get; }
        internal Node Body { get; }
    }

    public sealed class Parsed
    {
        internal Parsed(Node root) => Root = root;
        internal Node Root { get; }
    }

    /// <summary>A formula problem; the message is what the visitor or author sees.</summary>
    private sealed class Failure(string message) : Exception(message);

    internal abstract record Node
    {
        internal sealed record Literal(BdJson Value) : Node;
        internal sealed record Variable(string Name) : Node;
        internal sealed record Member(Node Of, string Key) : Node;
        internal sealed record Unary(string Op, Node Arg) : Node;
        internal sealed record Binary(string Op, Node Left, Node Right) : Node;
        internal sealed record Call(string Name, IReadOnlyList<Node> Args) : Node;
    }

    private static readonly IReadOnlyDictionary<string, UserFunction> NoFunctions = new Dictionary<string, UserFunction>();

    /// <summary>Parse once, evaluate many times. Null when it doesn't parse; <paramref name="error"/> says why.</summary>
    public static Parsed? TryParse(string source, out string? error)
    {
        try
        {
            error = null;
            return new Parsed(new Parser(Tokenize(source)).Parse());
        }
        catch (Failure failure)
        {
            error = failure.Message;
        }
        catch (InsufficientExecutionStackException)
        {
            error = "Invalid formula.";
        }

        return null;
    }

    public static Result Evaluate(
        Parsed parsed,
        IReadOnlyDictionary<string, BdJson?> variables,
        IReadOnlyDictionary<string, UserFunction>? functions = null)
    {
        try
        {
            return new Result(Eval(parsed.Root, new Scope(variables, functions ?? NoFunctions, [])), null);
        }
        catch (Failure failure)
        {
            return new Result(null, failure.Message);
        }
        catch (InsufficientExecutionStackException)
        {
            return new Result(null, "Formula error.");
        }
    }

    public static Result Run(
        string source,
        IReadOnlyDictionary<string, BdJson?> variables,
        IReadOnlyDictionary<string, UserFunction>? functions = null) =>
        TryParse(source, out var error) is { } parsed
            ? Evaluate(parsed, variables, functions)
            : new Result(null, error);

    /// <summary>
    /// Business functions as formula functions, by the name a formula calls
    /// them. Each one evaluates its first output. A function whose formula
    /// doesn't parse is left out rather than failing the form.
    /// </summary>
    public static IReadOnlyDictionary<string, UserFunction> UserFunctions(
        IEnumerable<KeyValuePair<string, BdBusinessFunction>> definitions)
    {
        var functions = new Dictionary<string, UserFunction>();
        foreach (var (name, definition) in definitions)
        {
            if (definition.Outputs.Count == 0) continue;
            if (TryParse(definition.Outputs[0].Formula, out _) is not { } parsed) continue;
            functions[name] = new UserFunction(definition.Inputs.Select(input => input.Key).ToList(), parsed.Root);
        }

        return functions;
    }

    // Tokenizer

    private enum Kind
    {
        Num,
        Str,
        Ident,
        Op,
        LParen,
        RParen,
        Comma,
        Dot,
    }

    private readonly record struct Token(Kind Kind, string Text = "", double Number = 0);

    private static bool IsIdentStart(char c) => char.IsAsciiLetter(c) || c == '_';

    private static List<Token> Tokenize(string source)
    {
        var tokens = new List<Token>();
        var n = source.Length;
        var i = 0;
        while (i < n)
        {
            var c = source[i];
            if (c is ' ' or '\t' or '\n' or '\r')
            {
                i++;
            }
            else if (c == '"')
            {
                var text = new StringBuilder();
                i++;
                while (i < n && source[i] != '"')
                {
                    if (source[i] == '\\' && i + 1 < n) i++;
                    text.Append(source[i++]);
                }

                if (i >= n) throw new Failure("Unterminated string literal.");
                i++;
                tokens.Add(new Token(Kind.Str, text.ToString()));
            }
            else if (char.IsAsciiDigit(c) || (c == '.' && i + 1 < n && char.IsAsciiDigit(source[i + 1])))
            {
                var j = i;
                while (j < n && (char.IsAsciiDigit(source[j]) || source[j] == '.')) j++;
                if (j < n && source[j] is 'e' or 'E' && j + 1 < n)
                {
                    j++;
                    if (source[j] is '+' or '-') j++;
                    while (j < n && char.IsAsciiDigit(source[j])) j++;
                }

                var raw = source[i..j];
                var value = BdJS.Number(raw);
                if (double.IsNaN(value)) throw new Failure($"Invalid number \"{raw}\".");
                tokens.Add(new Token(Kind.Num, Number: value));
                i = j;
            }
            else if (IsIdentStart(c))
            {
                var j = i;
                while (j < n && (IsIdentStart(source[j]) || char.IsAsciiDigit(source[j]))) j++;
                tokens.Add(new Token(Kind.Ident, source[i..j]));
                i = j;
            }
            else if (c is '(' or ')' or ',' or '.')
            {
                tokens.Add(new Token(c switch { '(' => Kind.LParen, ')' => Kind.RParen, ',' => Kind.Comma, _ => Kind.Dot }));
                i++;
            }
            else if (i + 1 < n && source.Substring(i, 2) is "<=" or ">=" or "<>" or "==" or "!=" or "&&" or "||")
            {
                tokens.Add(new Token(Kind.Op, source.Substring(i, 2)));
                i += 2;
            }
            else if (c is '+' or '-' or '*' or '/' or '%' or '^' or '&' or '<' or '>' or '=' or '!')
            {
                tokens.Add(new Token(Kind.Op, c.ToString()));
                i++;
            }
            else
            {
                throw new Failure($"Unexpected character \"{c}\".");
            }
        }

        return tokens;
    }

    // Parser

    private sealed class Parser(List<Token> tokens)
    {
        private int _at;

        private Token? Peek() => _at < tokens.Count ? tokens[_at] : null;
        private bool Is(Kind kind) => Peek()?.Kind == kind;
        private bool IsOp(string op) => Peek() is { Kind: Kind.Op } token && token.Text == op;

        private bool IsWord(string word) =>
            Peek() is { Kind: Kind.Ident } token && string.Equals(token.Text, word, StringComparison.OrdinalIgnoreCase);

        private Token Eat(Kind kind, string name)
        {
            var token = Peek();
            _at++;
            return token is { } t && t.Kind == kind ? t : throw new Failure($"Expected {name}.");
        }

        public Node Parse()
        {
            var node = Or();
            return _at < tokens.Count ? throw new Failure("Unexpected trailing input.") : node;
        }

        private Node Or()
        {
            // A formula nested thousands deep is refused, not a crash.
            RuntimeHelpers.EnsureSufficientExecutionStack();
            var left = And();
            while (IsOp("||") || IsWord("OR"))
            {
                _at++;
                left = new Node.Binary("OR", left, And());
            }

            return left;
        }

        private Node And()
        {
            var left = Not();
            while (IsOp("&&") || IsWord("AND"))
            {
                _at++;
                left = new Node.Binary("AND", left, Not());
            }

            return left;
        }

        private Node Not()
        {
            if (!IsOp("!") && !IsWord("NOT")) return Comparison();
            RuntimeHelpers.EnsureSufficientExecutionStack();
            _at++;
            return new Node.Unary("NOT", Not());
        }

        private Node Comparison() => Chain(Concat, "=", "==", "<>", "!=", "<", ">", "<=", ">=");
        private Node Concat() => Chain(Add, "&");
        private Node Add() => Chain(Multiply, "+", "-");
        private Node Multiply() => Chain(Sign, "*", "/", "%");

        /// <summary>Operators that bind equally, read left to right.</summary>
        private Node Chain(Func<Node> operand, params ReadOnlySpan<string> ops)
        {
            var left = operand();
            while (Peek() is { Kind: Kind.Op } token && ops.Contains(token.Text))
            {
                _at++;
                left = new Node.Binary(token.Text, left, operand());
            }

            return left;
        }

        private Node Sign()
        {
            if (!IsOp("-") && !IsOp("+")) return Power();
            RuntimeHelpers.EnsureSufficientExecutionStack();
            var op = tokens[_at++].Text;
            return new Node.Unary(op, Sign());
        }

        private Node Power()
        {
            var value = Primary();
            if (!IsOp("^")) return value;
            _at++;
            return new Node.Binary("^", value, Sign());
        }

        private Node Primary()
        {
            var node = Atom();
            while (Is(Kind.Dot))
            {
                _at++;
                node = new Node.Member(node, Eat(Kind.Ident, "ident").Text);
            }

            return node;
        }

        private Node Atom()
        {
            var token = Peek() ?? throw new Failure("Unexpected end of formula.");
            _at++;
            switch (token.Kind)
            {
                case Kind.Num: return new Node.Literal(token.Number);
                case Kind.Str: return new Node.Literal(token.Text);
                case Kind.LParen:
                    var inner = Or();
                    Eat(Kind.RParen, "rparen");
                    return inner;
                case Kind.Ident:
                    var name = token.Text.ToUpperInvariant();
                    if (name == "TRUE") return new Node.Literal(true);
                    if (name == "FALSE") return new Node.Literal(false);
                    if (!Is(Kind.LParen)) return new Node.Variable(token.Text);
                    _at++;
                    var args = new List<Node>();
                    if (!Is(Kind.RParen))
                    {
                        args.Add(Or());
                        while (Is(Kind.Comma))
                        {
                            _at++;
                            args.Add(Or());
                        }
                    }

                    Eat(Kind.RParen, "rparen");
                    return new Node.Call(name, args);
                default: throw new Failure("Unexpected token.");
            }
        }
    }

    // Coercion

    private static double Num(BdJson v)
    {
        if (v is BdJson.Obj or BdJson.Arr) throw new Failure("Cannot use an object as a number.");
        var n = BdJS.Number(v);
        return v is BdJson.Str s && double.IsNaN(n) ? throw new Failure($"\"{s.Value}\" is not a number.") : n;
    }

    private static bool Truth(BdJson v) => v switch
    {
        BdJson.Bool b => b.Value,
        // NaN is not 0, so it counts as true, as in the TypeScript engine.
        BdJson.Num n => n.Value != 0,
        BdJson.Obj or BdJson.Arr => throw new Failure("Cannot use an object as a boolean."),
        BdJson.Str s => s.Value.Length > 0 && BdJS.Lower(s.Value) != "false",
        _ => false,
    };

    private static string Text(BdJson v) =>
        v is BdJson.Obj or BdJson.Arr ? throw new Failure("Cannot use an object as text.") : BdJS.String(v);

    /// <summary><c>**</c>: like <c>Math.Pow</c>, except <c>1 ** NaN</c> and <c>(±1) ** ±∞</c> are NaN.</summary>
    private static double Pow(double x, double exponent) =>
        double.IsNaN(exponent) || (Math.Abs(x) == 1 && double.IsInfinity(exponent)) ? double.NaN : Math.Pow(x, exponent);

    /// <summary><c>String.prototype.slice</c>.</summary>
    private static string Slice(string s, double start, double? end = null)
    {
        int Clamp(double v)
        {
            if (double.IsNaN(v)) return 0;
            var t = Math.Truncate(v);
            return (int)(t < 0 ? Math.Max(s.Length + t, 0) : Math.Min(t, s.Length));
        }

        var from = Clamp(start);
        var to = end is { } e ? Clamp(e) : s.Length;
        return from < to ? s[from..to] : "";
    }

    private static long Date(BdJson v) => BdDates.Parse(v) ?? throw new Failure("Invalid date.");

    private static double MonthsBetween(long start, long end)
    {
        var a = BdDates.UtcParts(start);
        var b = BdDates.UtcParts(end);
        return (b.Year - a.Year) * 12 + (b.Month - a.Month) - (b.Day < a.Day ? 1 : 0);
    }

    private static double YearsBetween(long start, long end)
    {
        var a = BdDates.UtcParts(start);
        var b = BdDates.UtcParts(end);
        // Feb 29 in a common year rolls to Mar 1, as `Date.UTC` does.
        return b.Year - a.Year - (end < BdDates.UtcMillis(b.Year, a.Month, a.Day) ? 1 : 0);
    }

    private static string FileType(string url)
    {
        var path = BdJS.Trim(url.Split('?', '#')[0]);
        var dot = path.LastIndexOf('.');
        return dot < 0 ? "other" : BdJS.Lower(path[(dot + 1)..]) switch
        {
            "png" or "jpg" or "jpeg" or "gif" or "webp" or "svg" or "avif" or "heic" => "image",
            "mp4" or "mov" or "webm" or "mkv" or "avi" => "video",
            "mp3" or "wav" or "m4a" or "flac" or "ogg" or "aac" => "audio",
            "pdf" => "pdf",
            "doc" or "docx" or "txt" or "rtf" or "md" or "pages" => "doc",
            "xls" or "xlsx" or "csv" or "numbers" => "spreadsheet",
            "zip" or "rar" or "7z" or "tar" or "gz" => "archive",
            _ => "other",
        };
    }

    /// <summary>One left-to-right pass, longest find first, so a replacement is never itself re-matched.</summary>
    private static string SubstituteAll(string text, IEnumerable<(string Find, string Replace)> pairs)
    {
        var ordered = pairs.Where(pair => pair.Find.Length > 0).OrderByDescending(pair => pair.Find.Length).ToList();
        if (ordered.Count == 0) return text;
        var result = new StringBuilder();
        for (var i = 0; i < text.Length;)
        {
            var hit = ordered.FindIndex(pair => string.CompareOrdinal(text, i, pair.Find, 0, pair.Find.Length) == 0);
            if (hit < 0)
            {
                result.Append(text[i++]);
                continue;
            }

            result.Append(ordered[hit].Replace);
            i += ordered[hit].Find.Length;
        }

        return result.ToString();
    }

    [GeneratedRegex("[\\u0300-\\u036f]")]
    private static partial Regex CombiningMarks();

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NotSlug();

    private static string Slugify(string text)
    {
        string folded;
        try
        {
            folded = text.Normalize(NormalizationForm.FormKD);
        }
        catch (ArgumentException)
        {
            // Half of a surrogate pair: no letters to fold, and it becomes a dash.
            folded = text;
        }

        return NotSlug().Replace(BdJS.Lower(CombiningMarks().Replace(folded, "")), "-").Trim('-');
    }

    private static double Haversine(double lat1, double lng1, double lat2, double lng2, bool miles)
    {
        static double Rad(double degrees) => degrees * Math.PI / 180;
        var a = Math.Pow(Math.Sin(Rad(lat2 - lat1) / 2), 2)
            + Math.Cos(Rad(lat1)) * Math.Cos(Rad(lat2)) * Math.Pow(Math.Sin(Rad(lng2 - lng1) / 2), 2);
        var km = 2 * 6371 * Math.Asin(Math.Min(1, Math.Sqrt(a)));
        return miles ? km * 0.621371 : km;
    }

    /// <summary>
    /// <c>sort((a, b) => a - b)</c>: comparing with NaN says "equal", so NaN
    /// stays put instead of moving to one end.
    /// </summary>
    private static List<double> Sorted(IEnumerable<double> values)
    {
        var list = new List<double>();
        foreach (var value in values)
        {
            var at = list.Count;
            while (at > 0 && value - list[at - 1] < 0) at--;
            list.Insert(at, value);
        }

        return list;
    }

    // Functions

    /// <param name="Max">Null: any number of arguments.</param>
    private sealed record Function(int Min, int? Max, Func<IReadOnlyList<BdJson>, BdJson> Run);

    private static BdJson RoundTo(IReadOnlyList<BdJson> a, Func<double, double> round)
    {
        var scale = Pow(10, a.Count > 1 ? Num(a[1]) : 0);
        return round(Num(a[0]) * scale) / scale;
    }

    private static readonly Dictionary<string, Function> Functions = new()
    {
        ["SUM"] = new(1, null, a => a.Aggregate(0.0, (sum, x) => sum + Num(x))),
        ["PRODUCT"] = new(1, null, a => a.Aggregate(1.0, (product, x) => product * Num(x))),
        ["ABS"] = new(1, 1, a => Math.Abs(Num(a[0]))),
        ["ROUND"] = new(1, 2, a => RoundTo(a, BdJS.Round)),
        ["ROUNDUP"] = new(1, 2, a => RoundTo(a, Math.Ceiling)),
        ["ROUNDDOWN"] = new(1, 2, a => RoundTo(a, Math.Truncate)),
        ["CEILING"] = new(1, 1, a => Math.Ceiling(Num(a[0]))),
        ["FLOOR"] = new(1, 1, a => Math.Floor(Num(a[0]))),
        ["INT"] = new(1, 1, a => Math.Truncate(Num(a[0]))),
        ["MOD"] = new(2, 2, a => Num(a[0]) % Num(a[1])),
        ["POWER"] = new(2, 2, a => Pow(Num(a[0]), Num(a[1]))),
        ["SQRT"] = new(1, 1, a => Math.Sqrt(Num(a[0]))),
        ["SIGN"] = new(1, 1, a =>
        {
            var x = Num(a[0]);
            return x > 0 ? 1 : x < 0 ? -1 : x;
        }),
        ["EXP"] = new(1, 1, a => Math.Exp(Num(a[0]))),
        ["LN"] = new(1, 1, a => Math.Log(Num(a[0]))),
        ["LOG10"] = new(1, 1, a => Math.Log10(Num(a[0]))),
        ["AVERAGE"] = new(1, null, a => a.Aggregate(0.0, (sum, x) => sum + Num(x)) / a.Count),
        ["MIN"] = new(1, null, a => a.Select(Num).Aggregate(Math.Min)),
        ["MAX"] = new(1, null, a => a.Select(Num).Aggregate(Math.Max)),
        ["MEDIAN"] = new(1, null, a =>
        {
            var s = Sorted(a.Select(Num));
            var m = s.Count / 2;
            return s.Count % 2 == 1 ? s[m] : (s[m - 1] + s[m]) / 2;
        }),
        ["COUNT"] = new(1, null, a => a.Count(x => x switch
        {
            BdJson.Num => true,
            BdJson.Str s => BdJS.Trim(s.Value).Length > 0 && !double.IsNaN(BdJS.Number(s.Value)),
            _ => false,
        })),
        ["COUNTA"] = new(1, null, a => a.Count(x => !BdJson.IsBlank(x))),
        ["IF"] = new(2, 3, a => Truth(a[0]) ? a[1] : a.Count > 2 ? a[2] : false),
        ["AND"] = new(1, null, a => a.All(Truth)),
        ["OR"] = new(1, null, a => a.Any(Truth)),
        ["NOT"] = new(1, 1, a => !Truth(a[0])),
        ["XOR"] = new(1, null, a => a.Count(Truth) % 2 == 1),
        ["TRUE"] = new(0, 0, _ => true),
        ["FALSE"] = new(0, 0, _ => false),
        ["IFS"] = new(2, null, a =>
        {
            for (var i = 0; i + 1 < a.Count; i += 2)
            {
                if (Truth(a[i])) return a[i + 1];
            }

            throw new Failure("No IFS condition matched.");
        }),
        ["CHOOSE"] = new(2, null, a =>
        {
            var index = Math.Truncate(Num(a[0]));
            return index >= 0 && index < a.Count ? a[(int)index] : throw new Failure("CHOOSE index out of range.");
        }),
        ["SWITCH"] = new(3, null, a =>
        {
            var i = 1;
            for (; i + 1 < a.Count; i += 2)
            {
                if (a[i] == a[0]) return a[i + 1];
            }

            return i < a.Count ? a[i] : false;
        }),
        ["CONCATENATE"] = new(1, null, a => string.Concat(a.Select(Text))),
        ["LEN"] = new(1, 1, a => Text(a[0]).Length),
        ["LOWER"] = new(1, 1, a => BdJS.Lower(Text(a[0]))),
        ["UPPER"] = new(1, 1, a => BdJS.Upper(Text(a[0]))),
        ["SUBSTITUTE"] = new(3, null, a =>
        {
            var text = Text(a[0]);
            if (a.Count % 2 == 0)
            {
                throw new Failure(
                    "SUBSTITUTE needs find/replace in pairs — it got an odd number of arguments after the text.");
            }

            return SubstituteAll(text, a.Skip(1).Chunk(2).Select(pair => (Text(pair[0]), Text(pair[1]))).ToList());
        }),
        ["SLUGIFY"] = new(1, 1, a => Slugify(Text(a[0]))),
        ["TRIM"] = new(1, 1, a => BdJS.Trim(Text(a[0]))),
        ["LEFT"] = new(1, 2, a =>
        {
            var text = Text(a[0]);
            return Slice(text, 0, a.Count > 1 ? Num(a[1]) : 1);
        }),
        ["RIGHT"] = new(1, 2, a =>
        {
            var n = a.Count > 1 ? Num(a[1]) : 1;
            return Slice(Text(a[0]), -n);
        }),
        ["MID"] = new(3, 3, a =>
        {
            var start = Num(a[1]) - 1;
            var text = Text(a[0]);
            return Slice(text, start, start + Num(a[2]));
        }),
        ["FILETYPE"] = new(1, 1, a => FileType(Text(a[0]))),
        ["TODAY"] = new(0, 0, _ => BdDates.YmdText(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())),
        ["NOW"] = new(0, 0, _ => BdDates.IsoString(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())),
        ["YEAR"] = new(1, 1, a => BdDates.UtcParts(Date(a[0])).Year),
        ["MONTH"] = new(1, 1, a => BdDates.UtcParts(Date(a[0])).Month),
        ["DAY"] = new(1, 1, a => BdDates.UtcParts(Date(a[0])).Day),
        ["DAYS"] = new(2, 2, a => BdJS.Round((Date(a[0]) - Date(a[1])) / 86_400_000.0)),
        ["MINUTES"] = new(2, 2, a => Between("minutes", Date(a[0]), Date(a[1]))),
        ["HOURS"] = new(2, 3, a =>
        {
            var scale = Pow(10, a.Count > 2 ? Num(a[2]) : 2);
            var start = Date(a[0]);
            return BdJS.Round((Date(a[1]) - start) / 3_600_000.0 * scale) / scale;
        }),
        ["WEEKS"] = new(2, 2, a => Between("weeks", Date(a[0]), Date(a[1]))),
        ["MONTHS"] = new(2, 2, a => Between("months", Date(a[0]), Date(a[1]))),
        ["YEARS"] = new(2, 2, a => Between("years", Date(a[0]), Date(a[1]))),
        ["DATEDIFF"] = new(3, 3, a => Between(BdJS.Lower(Text(a[0])), Date(a[1]), Date(a[2]))),
        ["DISTANCE"] = new(4, 5, a =>
        {
            var miles = a.Count > 4 && BdJS.Lower(Text(a[4])) == "mi";
            return Haversine(Num(a[0]), Num(a[1]), Num(a[2]), Num(a[3]), miles);
        }),
    };

    private static double Between(string unit, long start, long end)
    {
        double ms = end - start;
        return unit switch
        {
            "minutes" => BdJS.Round(ms / 60_000),
            "hours" => BdJS.Round(ms / 3_600_000 * 100) / 100,
            "days" => BdJS.Round(ms / 86_400_000),
            "weeks" => Math.Truncate(ms / 604_800_000),
            "months" => MonthsBetween(start, end),
            "years" => YearsBetween(start, end),
            _ => throw new Failure($"Unknown DATEDIFF unit \"{unit}\"."),
        };
    }

    // Evaluator

    /// <param name="Running">The business functions being evaluated, to catch one that calls itself.</param>
    private sealed record Scope(
        IReadOnlyDictionary<string, BdJson?> Variables,
        IReadOnlyDictionary<string, UserFunction> Functions,
        IReadOnlyList<string> Running);

    private static BdJson Eval(Node node, Scope scope)
    {
        RuntimeHelpers.EnsureSufficientExecutionStack();
        switch (node)
        {
            case Node.Literal literal: return literal.Value;
            case Node.Variable variable:
                return FormsJson.NotNull(scope.Variables.GetValueOrDefault(variable.Name))
                    ?? throw new Failure($"Variable \"{variable.Name}\" has no value.");
            case Node.Member member:
                if (Eval(member.Of, scope) is not BdJson.Obj owner)
                {
                    throw new Failure($"Cannot read field \"{member.Key}\" of a non-object value.");
                }

                return FormsJson.NotNull(owner[member.Key]) ?? throw new Failure($"Field \"{member.Key}\" has no value.");
            case Node.Unary unary:
                if (unary.Op == "NOT") return !Truth(Eval(unary.Arg, scope));
                var x = Num(Eval(unary.Arg, scope));
                return unary.Op == "-" ? -x : x;
            case Node.Binary binary: return EvalBinary(binary, scope);
            default: return EvalCall((Node.Call)node, scope);
        }
    }

    private static BdJson EvalCall(Node.Call call, Scope scope)
    {
        var name = call.Name;
        if (Functions.TryGetValue(name, out var function))
        {
            var args = call.Args.Select(arg => Eval(arg, scope)).ToList();
            return args.Count < function.Min || args.Count > function.Max
                ? throw new Failure($"{name} got the wrong number of arguments.")
                : function.Run(args);
        }

        if (!scope.Functions.TryGetValue(name, out var user)) throw new Failure($"Unknown function \"{name}\".");
        if (scope.Running.Contains(name)) throw new Failure($"Circular function reference: \"{name}\".");
        if (call.Args.Count != user.Parameters.Count)
        {
            throw new Failure($"{name} expects {user.Parameters.Count} argument(s).");
        }

        var values = new Dictionary<string, BdJson?>();
        for (var i = 0; i < call.Args.Count; i++) values[user.Parameters[i]] = Eval(call.Args[i], scope);
        return Eval(user.Body, new Scope(values, scope.Functions, [.. scope.Running, name]));
    }

    private static BdJson EvalBinary(Node.Binary node, Scope scope)
    {
        // The second half runs only when it can change the answer.
        if (node.Op == "AND") return Truth(Eval(node.Left, scope)) && Truth(Eval(node.Right, scope));
        if (node.Op == "OR") return Truth(Eval(node.Left, scope)) || Truth(Eval(node.Right, scope));
        var l = Eval(node.Left, scope);
        var r = Eval(node.Right, scope);
        switch (node.Op)
        {
            case "+": return Num(l) + Num(r);
            case "-": return Num(l) - Num(r);
            case "*": return Num(l) * Num(r);
            case "/" or "%":
                var divisor = Num(r);
                if (divisor == 0) throw new Failure("Division by zero.");
                return node.Op == "/" ? Num(l) / divisor : Num(l) % divisor;
            case "^": return Pow(Num(l), Num(r));
            case "&": return Text(l) + Text(r);
            case "=" or "==": return SameLoosely(l, r);
            case "<>" or "!=": return !SameLoosely(l, r);
            case "<": return Compare(l, r) < 0;
            case ">": return Compare(l, r) > 0;
            case "<=": return Compare(l, r) <= 0;
            case ">=": return Compare(l, r) >= 0;
            default: throw new Failure($"Unknown operator \"{node.Op}\".");
        }
    }

    private static bool SameLoosely(BdJson l, BdJson r)
    {
        if (l is BdJson.Num || r is BdJson.Num)
        {
            var a = BdJS.Number(l);
            var b = BdJS.Number(r);
            if (!double.IsNaN(a) && !double.IsNaN(b)) return a == b;
        }

        return Text(l) == Text(r);
    }

    private static double Compare(BdJson l, BdJson r) =>
        l is BdJson.Num || r is BdJson.Num ? Num(l) - Num(r) : string.CompareOrdinal(Text(l), Text(r));
}
