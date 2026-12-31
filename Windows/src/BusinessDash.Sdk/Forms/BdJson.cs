using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BusinessDash.Forms;

/// <summary>
/// A form value: the JSON the BD form schema and submissions are made of.
/// </summary>
/// <remarks>
/// A form answer is not one C# type. A text field holds a string, a checkbox
/// group a list, an address an object, a rating a number, so values travel as
/// JSON and each element reads the shape it owns. Keeping the JSON as JSON is
/// also what lets a form gain an element the app was built without: the value
/// round-trips untouched. Values never change once made, and compare by content.
/// </remarks>
[JsonConverter(typeof(BdJsonConverter))]
public abstract class BdJson : IEquatable<BdJson>
{
    private BdJson()
    {
    }

    public static readonly BdJson Null = new NullValue();
    public static readonly BdJson True = new Bool(true);
    public static readonly BdJson False = new Bool(false);
    internal static readonly BdJson EmptyList = new Arr([]);
    internal static readonly BdJson EmptyObject = new Obj(new OrderedDictionary<string, BdJson>());

    private sealed class NullValue : BdJson
    {
        public override bool Equals(BdJson? other) => other is NullValue;
        public override int GetHashCode() => 0;
    }

    public sealed class Bool(bool value) : BdJson
    {
        public bool Value { get; } = value;
        public override bool Equals(BdJson? other) => other is Bool b && b.Value == Value;
        public override int GetHashCode() => Value ? 1 : 2;
    }

    /// <summary>Compares like a JS number: <c>0 == -0</c>, and NaN equals nothing.</summary>
    public sealed class Num(double value) : BdJson
    {
        public double Value { get; } = value;
#pragma warning disable CA2242 // NaN equalling nothing is the point.
        public override bool Equals(BdJson? other) => other is Num n && n.Value == Value;
#pragma warning restore CA2242
        public override int GetHashCode() => Value == 0 ? 0 : Value.GetHashCode();
    }

    public sealed class Str(string value) : BdJson
    {
        public string Value { get; } = value;
        public override bool Equals(BdJson? other) => other is Str s && s.Value == Value;
        public override int GetHashCode() => Value.GetHashCode(StringComparison.Ordinal);
    }

    public sealed class Arr(IReadOnlyList<BdJson> items) : BdJson
    {
        public IReadOnlyList<BdJson> Items { get; } = items;
        public override bool Equals(BdJson? other) => other is Arr a && Items.SequenceEqual(a.Items);

        public override int GetHashCode()
        {
            var hash = new HashCode();
            foreach (var item in Items) hash.Add(item);
            return hash.ToHashCode();
        }
    }

    /// <summary>An object. Its keys keep the order they were added in.</summary>
    public sealed class Obj(IReadOnlyDictionary<string, BdJson> fields) : BdJson
    {
        public IReadOnlyDictionary<string, BdJson> Fields { get; } = fields;
        public override bool Equals(BdJson? other) => other is Obj o && SameFields(Fields, o.Fields);

        public override int GetHashCode()
        {
            var hash = Fields.Count;
            foreach (var (key, value) in Fields) hash ^= HashCode.Combine(key, value);
            return hash;
        }
    }

    public abstract bool Equals(BdJson? other);
    public abstract override int GetHashCode();
    public sealed override bool Equals(object? other) => other is BdJson json && Equals(json);
    public static bool operator ==(BdJson? a, BdJson? b) => a is null ? b is null : a.Equals(b);
    public static bool operator !=(BdJson? a, BdJson? b) => !(a == b);

    internal static bool SameFields(IReadOnlyDictionary<string, BdJson> a, IReadOnlyDictionary<string, BdJson> b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a.Count != b.Count) return false;
        foreach (var (key, value) in a)
        {
            if (!b.TryGetValue(key, out var other) || !value.Equals(other)) return false;
        }

        return true;
    }

    public string? StringValue => (this as Str)?.Value;
    public double? DoubleValue => (this as Num)?.Value;
    public bool? BoolValue => (this as Bool)?.Value;
    public IReadOnlyList<BdJson>? ArrayValue => (this as Arr)?.Items;
    public IReadOnlyDictionary<string, BdJson>? ObjectValue => (this as Obj)?.Fields;
    public bool IsNull => this is NullValue;

    /// <summary>Strings of a list value, skipping anything that isn't a string.</summary>
    public IReadOnlyList<string> StringArray =>
        ArrayValue?.Select(item => item.StringValue).OfType<string>().ToList() ?? [];

    /// <summary>One key of an object. Null when it's missing, or this isn't an object.</summary>
    public BdJson? this[string key] => ObjectValue?.GetValueOrDefault(key);

    public static BdJson Of(string value) => new Str(value);
    public static BdJson Of(double value) => new Num(value);
    public static BdJson Of(bool value) => value ? True : False;
    public static BdJson List(params IEnumerable<BdJson> items) => new Arr(items.ToList());
    public static BdJson List(IEnumerable<string> items) => new Arr(items.Select(Of).ToList());

    public static BdJson Object(params IEnumerable<(string Key, BdJson Value)> pairs)
    {
        var fields = new OrderedDictionary<string, BdJson>();
        foreach (var (key, value) in pairs) fields[key] = value;
        return new Obj(fields);
    }

    public static implicit operator BdJson(string value) => Of(value);
    public static implicit operator BdJson(double value) => Of(value);
    public static implicit operator BdJson(bool value) => Of(value);

    /// <summary>JS's "no answer": absent, <c>null</c> and <c>""</c>. An empty list is not blank.</summary>
    public static bool IsBlank(BdJson? value) => value switch
    {
        null or NullValue => true,
        Str s => s.Value.Length == 0,
        _ => false,
    };

    /// <summary>Reads JSON text. Throws a <see cref="JsonException"/> when it isn't JSON.</summary>
    public static BdJson Parse(string text)
    {
        using var document = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = MaxDepth });
        return From(document.RootElement);
    }

    /// <summary><see cref="Parse"/>, or null when it isn't JSON.</summary>
    public static BdJson? TryParse(string text)
    {
        try
        {
            return Parse(text);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal const int MaxDepth = 512;

    public static BdJson From(JsonElement element)
    {
        try
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.True: return True;
                case JsonValueKind.False: return False;
                case JsonValueKind.Number: return new Num(element.GetDouble());
                case JsonValueKind.String: return new Str(element.GetString()!);
                case JsonValueKind.Array: return new Arr(element.EnumerateArray().Select(From).ToList());
                case JsonValueKind.Object:
                    var fields = new OrderedDictionary<string, BdJson>();
                    foreach (var property in element.EnumerateObject()) fields[property.Name] = From(property.Value);
                    return new Obj(fields);
                default: return Null;
            }
        }
        catch (InvalidOperationException error)
        {
            // Half of a surrogate pair written as an escape.
            throw new JsonException("The JSON holds text that can't be read.", error);
        }
    }

    /// <summary><c>JSON.stringify</c>, optionally with sorted keys.</summary>
    public string ToJsonString(bool sortKeys = false)
    {
        var text = new StringBuilder();
        Write(this, text, sortKeys);
        return text.ToString();
    }

    public override string ToString() => ToJsonString();

    private static void Write(BdJson value, StringBuilder text, bool sortKeys)
    {
        switch (value)
        {
            case Bool b:
                text.Append(b.Value ? "true" : "false");
                break;
            case Num n:
                text.Append(double.IsFinite(n.Value) ? BdJS.String(n.Value) : "null");
                break;
            case Str s:
                WriteString(s.Value, text);
                break;
            case Arr a:
                text.Append('[');
                for (var i = 0; i < a.Items.Count; i++)
                {
                    if (i > 0) text.Append(',');
                    Write(a.Items[i], text, sortKeys);
                }

                text.Append(']');
                break;
            case Obj o:
                text.Append('{');
                var first = true;
                var keys = sortKeys ? o.Fields.Keys.Order(StringComparer.Ordinal) : o.Fields.Keys;
                foreach (var key in keys)
                {
                    if (!first) text.Append(',');
                    first = false;
                    WriteString(key, text);
                    text.Append(':');
                    Write(o.Fields[key], text, sortKeys);
                }

                text.Append('}');
                break;
            default:
                text.Append("null");
                break;
        }
    }

    private static void WriteString(string s, StringBuilder text)
    {
        text.Append('"');
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            switch (c)
            {
                case '"': text.Append("\\\""); break;
                case '\\': text.Append("\\\\"); break;
                case '\b': text.Append("\\b"); break;
                case '\f': text.Append("\\f"); break;
                case '\n': text.Append("\\n"); break;
                case '\r': text.Append("\\r"); break;
                case '\t': text.Append("\\t"); break;
                default:
                    var paired = char.IsHighSurrogate(c) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]);
                    if (paired) text.Append(c).Append(s[++i]);
                    else if (c < ' ' || char.IsSurrogate(c)) text.Append("\\u").Append(((int)c).ToString("x4"));
                    else text.Append(c);
                    break;
            }
        }

        text.Append('"');
    }
}

/// <summary>Reads and writes <see cref="BdJson"/> through System.Text.Json.</summary>
public sealed class BdJsonConverter : JsonConverter<BdJson>
{
    public override bool HandleNull => true;

    public override BdJson Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        return BdJson.From(document.RootElement);
    }

    public override void Write(Utf8JsonWriter writer, BdJson value, JsonSerializerOptions options)
    {
        if (value is null) writer.WriteNullValue();
        else writer.WriteRawValue(value.ToJsonString());
    }
}

/// <summary>How the engine reads the platform's JSON into its own types.</summary>
internal static class FormsJson
{
    /// <summary>
    /// Unknown keys are skipped. A missing required value fails, which is what
    /// lets <see cref="Lenient{T}"/> treat a broken block as absent.
    /// </summary>
    internal static readonly JsonSerializerOptions Options = Make();

    private static JsonSerializerOptions Make()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            NumberHandling = JsonNumberHandling.AllowReadingFromString,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            RespectNullableAnnotations = true,
            RespectRequiredConstructorParameters = true,
            MaxDepth = BdJson.MaxDepth,
            Converters = { new BdQuizQuestionStatusConverter(), new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        };
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }

    internal static T Read<T>(BdJson json) =>
        JsonSerializer.Deserialize<T>(json.ToJsonString(), Options) ?? throw new JsonException("The value was null.");

    internal static BdJson Write<T>(T value) => BdJson.Parse(JsonSerializer.Serialize(value, Options));

    /// <summary>
    /// Read one block leniently: a malformed config on one element must not
    /// take the whole form down, so it reads as absent and the element falls
    /// back to its defaults.
    /// </summary>
    internal static T? Lenient<T>(BdJson? json) where T : class
    {
        if (json is null || json.IsNull) return null;
        try
        {
            return JsonSerializer.Deserialize<T>(json.ToJsonString(), Options);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>JSON <c>null</c> as no value at all.</summary>
    internal static BdJson? NotNull(BdJson? json) => json is null || json.IsNull ? null : json;
}
