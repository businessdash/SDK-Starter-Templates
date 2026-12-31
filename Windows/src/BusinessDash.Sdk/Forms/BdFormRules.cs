using System.Text.RegularExpressions;

namespace BusinessDash.Forms;

/// <summary>A required field with no answer, found by the required-field walk.</summary>
/// <param name="Path">
/// Unique per instance: the id at the top level, <c>repeater[2].child</c>
/// inside a repeater. Errors are keyed by this.
/// </param>
public sealed record BdMissingField(string Id, string Label, string Path);

/// <summary>A value problem found by the client-side validation walk.</summary>
public sealed record BdInvalidField(string Id, string Label, string Path, string Reason);

/// <summary>Resolves a rule's compared value for a <c>collection_select</c> source with <c>MatchField</c>.</summary>
public delegate BdJson? BdMatchResolver(BdConditionRule rule, BdJson? stored);

/// <summary>
/// BD's form rules, ported from the server validator
/// (<c>apps/web/src/server/forms/validate.ts</c>) and the shared condition module.
/// </summary>
/// <remarks>
/// The server is the authority: it re-runs all of this on submit. The point of
/// running it here first is that a visitor learns "this is required" or "that
/// isn't an email" next to the field, before a round trip, and is never told
/// something the server would then contradict. So these functions follow the
/// server line for line, including its quirks.
/// </remarks>
public static partial class BdFormRules
{
    // Limits (server `validate.ts`)
    private const int MaxStringLength = 50_000;
    private const int MaxTextareaLength = 200_000;
    private const int MaxArrayLength = 500;
    private const int MaxPhoneLength = 64;
    private const int MaxDateLength = 64;
    private const int MaxAddressPartLength = 512;
    private const int MaxNamePartLength = 128;
    private const int MaxNameLength = 1024;
    private const int MaxNicknames = 20;
    private const int MaxFilePartLength = 4096;
    private const int MaxIconNameLength = 64;
    private const int MaxRichTextLength = 20_000;
    private const int MaxKeys = 500;

    private const string Ws = BdJS.WsClass;

    [GeneratedRegex($@"\A[^{Ws}@]+@[^{Ws}@]+\.[^{Ws}@]{{2,}}\z")]
    private static partial Regex Email();

    [GeneratedRegex($@"\A([hH][tT][tT][pP][sS]?://)?([a-zA-Z0-9](?:[a-zA-Z0-9-]{{0,61}}[a-zA-Z0-9])?\.)+[a-zA-Z]{{2,}}(?::[0-9]{{1,5}})?(?:[/?#][^{Ws}]*)?\z")]
    private static partial Regex Url();

    [GeneratedRegex(@"\A#(?:[0-9a-fA-F]{3}|[0-9a-fA-F]{6})\z")]
    private static partial Regex HexColor();

    [GeneratedRegex(@"\A[a-z0-9]+(?:-[a-z0-9]+)*\z")]
    private static partial Regex IconName();

    [GeneratedRegex(@"\A[0-9]{4}-(0[1-9]|1[0-2])\z")]
    private static partial Regex MonthYear();

    [GeneratedRegex(@"\A([0-9]{4})-([0-9]{1,2})\z")]
    private static partial Regex LooseMonthYear();

    [GeneratedRegex(@"\A[0-9]{5}(-[0-9]{4})?\z")]
    private static partial Regex UsZip();

    [GeneratedRegex(@"\A/(.*)/([dgimsuvy]*)\z", RegexOptions.Singleline)]
    private static partial Regex RegexLiteral();

    [GeneratedRegex("<[^>]*>")]
    private static partial Regex HtmlTag();

    [GeneratedRegex("[^a-zA-Z0-9]+")]
    private static partial Regex NotAlphanumeric();

    // Author regex

    /// <summary>
    /// Compile an author's pattern: a bare source or a <c>/source/flags</c>
    /// literal. A broken pattern is null and never blocks a submission.
    /// </summary>
    public static Regex? CompileFieldRegex(string raw)
    {
        var trimmed = BdJS.Trim(raw);
        var literal = RegexLiteral().Match(trimmed);
        return (literal.Success
                ? BdFormRegex.Compile(literal.Groups[1].Value, literal.Groups[2].Value)
                : BdFormRegex.Compile(trimmed, ""))
            ?? BdFormRegex.Compile(raw, "");
    }

    // Conditions

    public static bool EvalClause(BdJson? value, string op, string target) => op switch
    {
        "eq" => BdJS.String(value) == target,
        "neq" => BdJS.String(value) != target,
        "contains" => BdJS.Lower(BdJS.String(value)).Contains(BdJS.Lower(target), StringComparison.Ordinal),
        "gt" => BdJS.Number(value) > BdJS.Number(target),
        "lt" => BdJS.Number(value) < BdJS.Number(target),
        "is_empty" => BdJson.IsBlank(value),
        "is_not_empty" => !BdJson.IsBlank(value),
        _ => true,
    };

    public static IReadOnlyList<BdConditionRule.Clause> Clauses(BdConditionRule? rule) => rule switch
    {
        { Clauses.Count: > 0 } => rule.Clauses,
        { Operator: { } op } => [new BdConditionRule.Clause(op, rule.Value)],
        _ => [],
    };

    /// <summary>
    /// Evaluate a rule. <paramref name="resolve"/> returns the value the rule
    /// compares, which is usually <c>data[rule.FieldId]</c> but resolves a
    /// collection record's column when <c>MatchField</c> is set.
    /// </summary>
    public static bool EvalCondition(BdConditionRule? rule, Func<BdConditionRule, BdJson?> resolve)
    {
        if (rule?.FieldId is null) return true;
        var clauses = Clauses(rule);
        if (clauses.Count == 0) return true;
        var value = resolve(rule);
        bool Test(BdConditionRule.Clause clause) => EvalClause(value, clause.Operator, clause.Value ?? "");
        return rule.Match == "any" ? clauses.Any(Test) : clauses.All(Test);
    }

    public static bool EvalCondition(BdConditionRule? rule, IReadOnlyDictionary<string, BdJson> data) =>
        EvalCondition(rule, r => data.GetValueOrDefault(r.FieldId ?? ""));

    /// <summary>Only a <c>condition_block</c> or an <c>input_group</c> can be hidden by a rule.</summary>
    public static bool IsNodeVisible(BdFormField node, Func<BdConditionRule, BdJson?> resolve) =>
        node.Type is not ("condition_block" or "input_group") || EvalCondition(node.ConditionRule, resolve);

    /// <summary>
    /// Single-page: one step holding everything. Consecutive: each visible
    /// top-level node is a step, so a hidden page is skipped, not shown blank.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<BdFormField>> ComputeSteps(
        IReadOnlyList<BdFormField> fields, bool consecutive, Func<BdConditionRule, BdJson?> resolve) =>
        consecutive
            ? fields.Where(field => IsNodeVisible(field, resolve)).Select(field => (IReadOnlyList<BdFormField>)[field]).ToList()
            : [fields];

    // Emptiness (server `isEmpty`)

    private static bool EmptyList(BdJson? value) => value?.ArrayValue is not { Count: > 0 };
    private static bool EmptyText(BdJson? value) => value?.StringValue is not { Length: > 0 };

    public static bool IsEmpty(BdFormField field, BdJson? value)
    {
        bool Lacks(params ReadOnlySpan<string> keys)
        {
            foreach (var key in keys)
            {
                if (IsFalsy(value?[key])) return true;
            }

            return false;
        }

        switch (field.Type)
        {
            case "checkbox" or "tags" or "file_upload": return EmptyList(value);
            case "collection_select": return field.CollectionSelectConfig?.Multi == true ? EmptyList(value) : EmptyText(value);
            case "choice_cards": return field.ChoiceConfig?.Mode == "multi" ? EmptyList(value) : EmptyText(value);
            case "month_year": return EmptyText(value);
            case "rich_text_input":
                return value?.StringValue is not { } html || BdJS.Trim(HtmlTag().Replace(html, "")).Length == 0;
            // Consent: empty unless exactly true. Otherwise any explicit
            // choice, true or false, is an answer.
            case "boolean": return field.MustBeTrue == true ? value != BdJson.True : value?.BoolValue is null;
            case "schedule":
                return EmptyText(value?["slotStartAt"]) && value?["asap"] != BdJson.True
                    && EmptyList(value?["days"]) && EmptyList(value?["times"]);
            case "multi_populator": return value?.ArrayValue is not { } entries || !entries.Any(InstanceHasValue);
            case "date_range": return Lacks("start", "end");
            case "address": return Lacks("line1", "city", "state", "zip");
            case "name":
                return BdJS.Trim(value?["first"]?.StringValue ?? "").Length == 0
                    || BdJS.Trim(value?["last"]?.StringValue ?? "").Length == 0;
            case "time_picker":
                return (field.TimeConfig?.Mode ?? "simple") switch
                {
                    "time_block" => Lacks("start", "end"),
                    "appointment" => Lacks("date", "time"),
                    _ => BdJson.IsBlank(value),
                };
            case "star_rating": return value?.DoubleValue is not { } stars || stars <= 0;
            // 0 is a real answer (😞 very unhappy), not a missing one.
            case "happiness_rating": return value?.DoubleValue is null;
            case "measurement": return value?["value"]?.DoubleValue is null;
            case "url": return EmptyText(value?["url"]);
            default: return BdJson.IsBlank(value);
        }
    }

    /// <summary>JS falsiness for the <c>!v?.x</c> checks in the server's rules.</summary>
    private static bool IsFalsy(BdJson? value) => value switch
    {
        null => true,
        BdJson.Bool b => !b.Value,
        BdJson.Num n => n.Value == 0 || double.IsNaN(n.Value),
        BdJson.Str s => s.Value.Length == 0,
        _ => value.IsNull,
    };

    internal static bool InstanceHasValue(BdJson instance) =>
        instance.ObjectValue?.Values.Any(value => value is BdJson.Arr list ? list.Items.Count > 0 : !BdJson.IsBlank(value)) ?? false;

    // Value validation (server `validateValue`)

    private static bool IsWhole(double n) => Math.Truncate(n) == n;

    private static string Digits(string text) => string.Concat(text.Where(char.IsAsciiDigit));

    /// <summary>A list of strings: <c>type</c>, <c>max</c> or <c>options</c> when it isn't one.</summary>
    private static string? ListProblem(BdJson value, IReadOnlyCollection<string>? offered = null, int? maxLength = null)
    {
        if (value.ArrayValue is not { } items) return "type";
        if (items.Count > MaxArrayLength) return "max";
        foreach (var item in items)
        {
            if (item.StringValue is not { } text) return "type";
            if (text.Length > maxLength) return "max";
            if (offered is not null && !offered.Contains(text)) return "options";
        }

        return null;
    }

    private static string? ObjectProblem(BdJson value, int maxLength) =>
        value.ObjectValue is { } parts && OnlyBoundedPrimitives(parts, maxLength) ? null : "type";

    /// <summary>
    /// Why a non-empty value doesn't conform to its field, or null when it
    /// does. Reasons are the server's: <c>type</c>, <c>format</c>, <c>min</c>,
    /// <c>max</c>, <c>options</c>, <c>regex</c>, <c>business_email</c>. Empty
    /// values always pass here; required-ness is the required walk's job.
    /// </summary>
    public static string? ValidateValue(BdFormField field, BdJson? value)
    {
        if (value is null || BdJson.IsBlank(value)) return null;
        var text = value.StringValue;
        var offered = field.AllowCustom == true ? null : field.Options;
        switch (field.Type)
        {
            case "email":
                if (text is null) return "type";
                if (text.Length > MaxStringLength) return "max";
                if (!Email().IsMatch(text)) return "format";
                return field.EmailConfig?.BusinessOnly == true && IsConsumerEmailDomain(EmailDomain(text) ?? "")
                    ? "business_email"
                    : null;
            case "url":
                if (value.ObjectValue is null) return "type";
                if (BdJson.IsBlank(value["url"])) return null;
                if (value["url"]?.StringValue is not { } link) return "type";
                if (link.Length > MaxStringLength) return "max";
                if (!Url().IsMatch(BdJS.Trim(link))) return "format";
                if (value["verified"] is { } verified && verified.StringValue is not ("unverified" or "safe" or "unsafe"))
                {
                    return "options";
                }

                return ObjectProblem(value, MaxStringLength);
            case "phone":
                if (text is null) return "type";
                if (text.Length > MaxPhoneLength) return "max";
                if (RegexFail(field, text) is { } mismatch) return mismatch;
                var digits = Digits(text);
                if (field.PhoneConfig?.International == true) return digits.Length is >= 7 and <= 15 ? null : "format";
                return digits.Length == 10 || (digits.Length == 11 && digits[0] == '1') ? null : "format";
            case "number" or "slider" or "stepper":
                if (value is not BdJson.Num && (text is null || BdJS.Trim(text).Length == 0)) return "type";
                var number = BdJS.Number(value);
                if (value is not BdJson.Num && double.IsNaN(number)) return "type";
                if (field.Type == "number" && field.AllowDecimal == false && !IsWhole(number)) return "format";
                if (field.Type == "number" && field.AllowNegative == false && number < 0) return "min";
                if (number < (field.Validation?.Min ?? field.SliderConfig?.Min)) return "min";
                return number > (field.Validation?.Max ?? field.SliderConfig?.Max) ? "max" : null;
            case "star_rating":
                if (value.DoubleValue is not { } stars) return "type";
                return stars < 0 || stars > (field.StarRatingConfig?.MaxStars ?? 5) + 0.0001 ? "max" : null;
            // Five faces valued 0–4 (0 = 😞 … 4 = very happy); nothing else is a face.
            case "happiness_rating":
                if (value.DoubleValue is not { } face) return "type";
                return IsWhole(face) && face is >= 0 and <= 4 ? null : "options";
            case "boolean": return value is BdJson.Bool ? null : "type";
            case "select" or "radio":
                if (text is null) return "type";
                if (text.Length > MaxStringLength) return "max";
                return offered is not null && !offered.Contains(text) ? "options" : null;
            case "collection_select":
                if (field.CollectionSelectConfig?.Multi == true) return ListProblem(value, maxLength: MaxStringLength);
                return text is null ? "type" : text.Length > MaxStringLength ? "max" : null;
            case "rich_text_input": return text is null ? "type" : text.Length > MaxRichTextLength ? "max" : null;
            case "month_year": return text is null ? "type" : MonthYear().IsMatch(text) ? null : "format";
            case "color_picker": return text is null ? "type" : HexColor().IsMatch(text) ? null : "format";
            case "icon_select":
                if (text is null) return "type";
                if (text.Length > MaxIconNameLength) return "max";
                if (!IconName().IsMatch(text)) return "format";
                return field.IconConfig?.AllowedIcons is { Count: > 0 } icons && !icons.Contains(text) ? "options" : null;
            case "image_input":
                if (text is null) return "type";
                if (text.Length > MaxStringLength) return "max";
                return Url().IsMatch(BdJS.Trim(text)) ? null : "format";
            case "tags": return ListProblem(value, maxLength: MaxStringLength);
            case "checkbox": return ListProblem(value, offered);
            case "service_selector":
                var services = field.ServiceConfig?.Options is { Count: > 0 } all ? all.Select(o => o.Id).ToList() : null;
                return ListProblem(value, services);
            case "choice_cards":
                var labels = field.ChoiceConfig?.Options is { Count: > 0 } cards ? cards.Select(o => o.Label).ToList() : null;
                if (field.ChoiceConfig?.Mode == "multi") return ListProblem(value, labels);
                if (text is null) return "type";
                if (text.Length > MaxStringLength) return "max";
                return labels is not null && !labels.Contains(text) ? "options" : null;
            case "file_upload":
                if (value.ArrayValue is not { } files) return "type";
                if (files.Count > Math.Min(field.FileConfig?.MaxFiles ?? MaxArrayLength, MaxArrayLength)) return "max";
                return files.Any(file => ObjectProblem(file, MaxFilePartLength) is not null) ? "type" : null;
            case "currency":
                if (value.DoubleValue is not { } amount || double.IsNaN(amount)) return "type";
                if (field.CurrencyConfig?.AllowNegative != true && amount < 0) return "format";
                return field.CurrencyConfig?.AllowDecimal == false && !IsWhole(amount) ? "format" : null;
            case "measurement":
                if (value.ObjectValue is null) return "type";
                if (BdJson.IsBlank(value["value"])) return null;
                if (value["value"]?.DoubleValue is not { } measured || double.IsNaN(measured)) return "type";
                if (value["unit"]?.StringValue is not { } unit) return "type";
                if (BdUnits.Category(field.UnitConfig?.Category) is { } category && !category.Contains(unit)) return "options";
                if (field.UnitConfig?.AllowDecimal == false && !IsWhole(measured)) return "format";
                return ObjectProblem(value, MaxDateLength);
            case "multi_populator": return RepeaterProblem(field, value);
            case "date_range": return ObjectProblem(value, MaxDateLength);
            case "time_picker":
                if ((field.TimeConfig?.Mode ?? "simple") != "simple") return ObjectProblem(value, MaxDateLength);
                return text is null ? "type" : text.Length > MaxDateLength ? "max" : null;
            case "address":
                if (ObjectProblem(value, MaxAddressPartLength) is { } broken) return broken;
                return value["zip"]?.StringValue is { } zip && !IsValidUSZip(zip) ? "format" : null;
            case "name": return NameProblem(value);
            case "schedule": return ScheduleProblem(value);
            // text / textarea / date / any plain-text input.
            default:
                if (value is BdJson.Num or BdJson.Bool) return null;
                if (text is null) return "type";
                return text.Length > (field.Type == "textarea" ? MaxTextareaLength : MaxStringLength)
                    ? "max"
                    : RegexFail(field, text);
        }
    }

    private static string? RepeaterProblem(BdFormField field, BdJson value)
    {
        if (value.ArrayValue is not { } entries) return "type";
        if (entries.Count > Math.Min(field.PopulatorConfig?.MaxInstances ?? 10, MaxArrayLength)) return "max";
        var known = InstanceValueFields(field.Children ?? []);
        foreach (var entry in entries)
        {
            if (entry.ObjectValue is not { } answers) return "type";
            if (answers.Count > MaxKeys) return "max";
            foreach (var (key, answer) in answers)
            {
                if (!known.TryGetValue(key, out var child)) return "options";
                if (ValidateValue(child, answer) is { } reason)
                {
                    return $"{(child.Label.Length > 0 ? child.Label : key)}: {reason}";
                }
            }
        }

        return null;
    }

    private static string? NameProblem(BdJson value)
    {
        if (value.ObjectValue is not { } parts) return "type";
        foreach (var (key, part) in parts)
        {
            if (key is not ("prefix" or "first" or "middle" or "last" or "suffix" or "nicknames" or "full" or "short"))
            {
                return "options";
            }

            if (key == "nicknames" || part.IsNull) continue;
            if (part.StringValue is not { } text) return "type";
            if (text.Length > (key is "full" or "short" ? MaxNameLength : MaxNamePartLength)) return "max";
        }

        switch (value["nicknames"])
        {
            case BdJson.Str written: return written.Value.Length > MaxNameLength ? "max" : null;
            case BdJson.Arr list:
                if (list.Items.Count > MaxNicknames) return "max";
                foreach (var item in list.Items)
                {
                    if (item.StringValue is not { } nickname) return "type";
                    if (nickname.Length > MaxNamePartLength) return "max";
                }

                return null;
            case { IsNull: false }: return "type";
            default: return null;
        }
    }

    private static string? ScheduleProblem(BdJson value)
    {
        if (value.ObjectValue is null) return "type";
        if (value["slotStartAt"] is { } slot)
        {
            if (slot.StringValue is not { } start) return "type";
            if (start.Length > MaxDateLength) return "max";
            if (BdDates.ParseInstant(start) is null) return "format";
        }

        if (value["asap"] is { } asap && asap is not BdJson.Bool) return "type";
        foreach (var key in (ReadOnlySpan<string>)["days", "times"])
        {
            if (value[key] is { } list && ListProblem(list, maxLength: MaxDateLength) is { } reason) return reason;
        }

        if (value["notes"] is not { } notes) return null;
        return notes.StringValue is not { } written ? "type" : written.Length > MaxStringLength ? "max" : null;
    }

    private static string? RegexFail(BdFormField field, string value) =>
        field.RegexPattern is { Length: > 0 } pattern
        && CompileFieldRegex(pattern) is { } regex
        && !BdFormRegex.Test(regex, value)
            ? "regex"
            : null;

    private static bool OnlyBoundedPrimitives(IReadOnlyDictionary<string, BdJson> parts, int maxLength) =>
        parts.Values.All(value => value switch
        {
            BdJson.Str s => s.Value.Length <= maxLength,
            BdJson.Arr or BdJson.Obj => false,
            _ => true,
        });

    /// <summary>Value-bearing fields inside a repeater, keyed by id and output key.</summary>
    private static Dictionary<string, BdFormField> InstanceValueFields(IReadOnlyList<BdFormField> children)
    {
        var known = new Dictionary<string, BdFormField>();
        void Walk(IReadOnlyList<BdFormField> nodes)
        {
            foreach (var field in nodes)
            {
                if (!BdFieldType.IsLayoutOnly(field.Type))
                {
                    known[field.Id] = field;
                    if (field.Key is not null) known[field.Key] = field;
                }

                if (field.Type != "multi_populator" && field.Children is not null) Walk(field.Children);
            }
        }

        Walk(children);
        return known;
    }

    /// <summary>A US ZIP (5 digits or ZIP+4), or nothing: an address left blank has no ZIP to check.</summary>
    public static bool IsValidUSZip(string zip) => BdJS.Trim(zip) is var z && (z.Length == 0 || UsZip().IsMatch(z));

    public static string? EmailDomain(string email)
    {
        var at = email.LastIndexOf('@');
        return at < 0 || at + 1 >= email.Length ? null : BdJS.Lower(BdJS.Trim(email[(at + 1)..]));
    }

    public static bool IsConsumerEmailDomain(string host)
    {
        var h = BdJS.Lower(BdJS.Trim(host));
        return FormsData.ConsumerEmailDomains.Contains(h)
            || h.EndsWith(".gmail.com", StringComparison.Ordinal)
            || h.EndsWith(".googlemail.com", StringComparison.Ordinal);
    }

    // Required walk (server `findMissingRequiredFields`)

    /// <summary>
    /// Every required field with no answer under the current conditions:
    /// hidden blocks and pages enforce nothing, an either/or needs one side,
    /// a required repeater needs an entry and each filled entry its own
    /// required fields, and consent must be <c>true</c>.
    /// </summary>
    public static IReadOnlyList<BdMissingField> FindMissingRequired(
        IReadOnlyList<BdFormField> fields, IReadOnlyDictionary<string, BdJson> data, BdMatchResolver? resolveMatch = null)
    {
        var missing = new List<BdMissingField>();
        WalkRequired(fields, WithDerivedFieldValues(fields, DeriveReferenceValues(fields, data)), "", resolveMatch, missing);
        return missing;
    }

    internal static Func<BdConditionRule, BdJson?> Resolver(
        IReadOnlyDictionary<string, BdJson> scope, BdMatchResolver? resolveMatch) => rule =>
    {
        var stored = scope.GetValueOrDefault(rule.FieldId ?? "");
        return rule.MatchField is not null && resolveMatch is not null ? resolveMatch(rule, stored) : stored;
    };

    private static string Or(string label, string fallback) => label.Length > 0 ? label : fallback;

    private static void WalkRequired(
        IReadOnlyList<BdFormField> nodes,
        IReadOnlyDictionary<string, BdJson> scope,
        string prefix,
        BdMatchResolver? resolveMatch,
        List<BdMissingField> missing)
    {
        var resolve = Resolver(scope, resolveMatch);
        foreach (var field in nodes)
        {
            var children = field.Children ?? [];
            switch (field.Type)
            {
                case "condition_block" or "input_group" or "flex_row":
                    if (IsNodeVisible(field, resolve)) WalkRequired(children, scope, prefix, resolveMatch, missing);
                    break;
                case "or_condition":
                    var answered = children.Where(child => SubtreeHasValue([child], scope, resolveMatch)).ToList();
                    if (children.Count > 0 && answered.Count == 0)
                    {
                        missing.Add(new BdMissingField(field.Id, Or(field.Label, "Either side required"), prefix + field.Id));
                    }

                    WalkRequired(answered, scope, prefix, resolveMatch, missing);
                    break;
                case "multi_populator":
                    var filled = (scope.GetValueOrDefault(field.Id)?.ArrayValue ?? []).Index()
                        .Where(entry => InstanceHasValue(entry.Item)).ToList();
                    if (field.Required && filled.Count == 0)
                    {
                        missing.Add(new BdMissingField(field.Id, Or(field.Label, "At least one entry required"), prefix + field.Id));
                    }

                    foreach (var (index, entry) in filled)
                    {
                        WalkRequired(children, entry.ObjectValue!, $"{prefix}{field.Id}[{index}].", resolveMatch, missing);
                    }

                    break;
                default:
                    if (!BdFieldType.IsStaticOrLayout(field.Type)
                        && (field.Required || field.MustBeTrue == true)
                        && IsEmpty(field, scope.GetValueOrDefault(field.Id)))
                    {
                        missing.Add(new BdMissingField(field.Id, Or(field.Label, "Untitled"), prefix + field.Id));
                    }

                    break;
            }
        }
    }

    /// <summary>
    /// Does any value-bearing leaf under these nodes hold an answer? Decides
    /// which side of an either/or the visitor chose.
    /// </summary>
    internal static bool SubtreeHasValue(
        IReadOnlyList<BdFormField> nodes, IReadOnlyDictionary<string, BdJson> data, BdMatchResolver? resolveMatch = null)
    {
        var resolve = Resolver(data, resolveMatch);
        return nodes.Any(field => BdFieldType.IsContainer(field.Type)
            ? IsNodeVisible(field, resolve) && SubtreeHasValue(field.Children ?? [], data, resolveMatch)
            : !BdFieldType.IsStaticOrLayout(field.Type) && !IsEmpty(field, data.GetValueOrDefault(field.Id)));
    }

    /// <summary>
    /// Concurrent reveal: show children up to and including the first one that
    /// still has a missing required answer.
    /// </summary>
    public static int ConcurrentRevealCount(IReadOnlyList<BdFormField> children, IReadOnlyDictionary<string, BdJson> data)
    {
        for (var i = 0; i < children.Count; i++)
        {
            if (FindMissingRequired([children[i]], data).Count > 0) return i + 1;
        }

        return children.Count;
    }

    // Derived values

    /// <summary>
    /// Hidden <c>reference_value</c> elements mirror their source once the
    /// source is complete (non-empty and passing its regex), else null.
    /// </summary>
    public static IReadOnlyDictionary<string, BdJson> DeriveReferenceValues(
        IReadOnlyList<BdFormField> fields, IReadOnlyDictionary<string, BdJson> data)
    {
        var byId = FieldsById(fields);
        var derived = new OrderedDictionary<string, BdJson>(data);
        foreach (var field in byId.Values.Where(field => field.Type == "reference_value"))
        {
            derived[field.Id] = BdJson.Null;
            if (field.ReferenceFieldId is not { } sourceId || !byId.TryGetValue(sourceId, out var source)) continue;
            var value = data.GetValueOrDefault(sourceId);
            if (value is null || IsEmpty(source, value) || RegexFail(source, BdJS.String(value)) is not null) continue;
            derived[field.Id] = value;
        }

        return derived;
    }

    /// <summary>
    /// One derived value per exploded checkbox option (<c>id::optionKey</c>),
    /// month/year part (<c>id::year</c>), and name part (<c>id::first</c>), so
    /// a condition can point at any of them.
    /// </summary>
    public static IReadOnlyDictionary<string, BdJson> WithDerivedFieldValues(
        IReadOnlyList<BdFormField> fields, IReadOnlyDictionary<string, BdJson> data)
    {
        var derived = new OrderedDictionary<string, BdJson>(data);
        foreach (var field in FieldsById(fields).Values)
        {
            var value = data.GetValueOrDefault(field.Id);
            if (field is { Type: "checkbox", ExplodeOptions: true, Options.Count: > 0 })
            {
                var picked = value?.StringArray ?? [];
                foreach (var (key, option) in CheckboxOptionKeys(field.OutputKey ?? ToOutputKey(field.Label), field.Options))
                {
                    derived[$"{field.Id}::{key}"] = picked.Contains(option);
                }
            }
            else if (field is { Type: "month_year", ExplodeMonthYear: true })
            {
                var parts = MonthYearParts(value);
                derived[$"{field.Id}::year"] = parts is { } y ? y.Year : BdJson.Null;
                derived[$"{field.Id}::month"] = parts is { } m ? m.Month : BdJson.Null;
            }
            else if (field.Type == "name")
            {
                var config = field.NameConfig;
                var parts = new List<string> { "first", "last", "full", "short" };
                if (config?.Prefix == true) parts.Add("prefix");
                if (config?.Middle == true) parts.Add("middle");
                if (config?.Suffix == true) parts.Add("suffix");
                if (config?.Nicknames == true) parts.Add("nicknames");
                foreach (var part in parts)
                {
                    derived[$"{field.Id}::{part}"] = NamePart(value, part) is { Length: > 0 } text ? text : BdJson.Null;
                }
            }
        }

        return derived;
    }

    internal static (int Year, int Month)? MonthYearParts(BdJson? raw)
    {
        var match = LooseMonthYear().Match(BdJS.Trim(raw?.StringValue ?? ""));
        return match.Success ? (int.Parse(match.Groups[1].ValueSpan), int.Parse(match.Groups[2].ValueSpan)) : null;
    }

    private static string? NamePart(BdJson? raw, string part)
    {
        if (raw?.ObjectValue is not { } parts) return null;
        if (part == "nicknames") return raw[part]?.ArrayValue is { } names ? string.Join(", ", names.Select(BdJS.String)) : null;
        if (raw[part]?.StringValue is { Length: > 0 } text) return text;
        return part switch
        {
            "full" => ComposeName(parts, NameParts),
            "short" => ComposeName(parts, ["first", "last"]),
            _ => null,
        };
    }

    public static IReadOnlyDictionary<string, BdFormField> FieldsById(IReadOnlyList<BdFormField> fields)
    {
        var byId = new OrderedDictionary<string, BdFormField>();
        void Walk(IReadOnlyList<BdFormField> nodes)
        {
            foreach (var field in nodes)
            {
                byId[field.Id] = field;
                if (field.Children is not null) Walk(field.Children);
            }
        }

        Walk(fields);
        return byId;
    }

    // Output keys

    private static string Capitalized(string word) => word.Length == 0 ? "" : char.ToUpperInvariant(word[0]) + word[1..];

    /// <summary>"Best time to reach:" → "bestTimeToReach". "" when the label has no usable characters.</summary>
    public static string ToOutputKey(string raw)
    {
        var words = NotAlphanumeric().Replace(raw, " ").ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var key = string.Concat(words.Select((word, i) => i == 0 ? word : Capitalized(word)));
        return key.Length > 0 && char.IsAsciiDigit(key[0]) ? "_" + key : key;
    }

    private static List<(string Key, string Option)> CheckboxOptionKeys(string fieldKey, IReadOnlyList<string> options)
    {
        var used = new HashSet<string>();
        var keys = new List<(string, string)>();
        foreach (var option in options)
        {
            var wanted = fieldKey + Capitalized(Or(ToOutputKey(option), "option"));
            var key = wanted;
            for (var n = 2; !used.Add(key); n++) key = $"{wanted}{n}";
            keys.Add((key, option));
        }

        return keys;
    }

    // Names

    private static readonly string[] NameParts = ["prefix", "first", "middle", "last", "suffix"];

    private static string ComposeName(IReadOnlyDictionary<string, BdJson> parts, IEnumerable<string> keys) =>
        string.Join(' ', keys
            .Select(key => BdJS.Trim(parts.GetValueOrDefault(key)?.StringValue ?? ""))
            .Where(part => part.Length > 0));

    /// <summary>Trimmed parts, nicknames split into a list, <c>full</c>/<c>short</c> recomputed.</summary>
    public static BdJson NormalizeNameValue(BdJson raw)
    {
        if (raw.ObjectValue is not { } parts) return raw;
        var name = new OrderedDictionary<string, BdJson>();
        foreach (var key in NameParts)
        {
            var text = BdJS.Trim(parts.GetValueOrDefault(key)?.StringValue ?? "");
            if (text.Length > 0) name[key] = text;
        }

        var written = raw["nicknames"] is BdJson.Str s ? s.Value.Split(',') : raw["nicknames"]?.StringArray ?? [];
        var nicknames = written.Select(BdJS.Trim).Where(nickname => nickname.Length > 0).ToList();
        if (nicknames.Count > 0) name["nicknames"] = BdJson.List(nicknames);
        name["full"] = ComposeName(name, NameParts);
        name["short"] = ComposeName(name, ["first", "last"]);
        return new BdJson.Obj(name);
    }

    // Seed + payload

    /// <summary>Starting values: what each element shows before the visitor touches it.</summary>
    public static IReadOnlyDictionary<string, BdJson> SeedInitialData(IReadOnlyList<BdFormField> fields)
    {
        var data = new OrderedDictionary<string, BdJson>();
        void Walk(IReadOnlyList<BdFormField> nodes)
        {
            foreach (var field in nodes)
            {
                if (!BdFieldType.IsLayoutOnly(field.Type) && field.Type != "calculation" && DefaultValue(field) is { } value)
                {
                    data[field.Id] = value;
                }

                if (field.Type != "multi_populator" && field.Children is not null) Walk(field.Children);
            }
        }

        Walk(fields);
        return data;
    }

    /// <summary>A field's starting value, or null for one that starts unanswered.</summary>
    public static BdJson? DefaultValue(BdFormField field)
    {
        switch (field.Type)
        {
            case "checkbox" or "tags": return BdJson.EmptyList;
            case "choice_cards" when field.ChoiceConfig?.Mode == "multi": return BdJson.EmptyList;
            case "choice_cards": return "";
            case "collection_select" when field.CollectionSelectConfig?.Multi == true: return BdJson.EmptyList;
            case "multi_populator": return BdJson.List(BdJson.EmptyObject);
            case "measurement":
                var category = BdUnits.Category(field.UnitConfig?.Category) ?? BdUnits.Category("length")!;
                return BdJson.Object(
                    ("value", ""),
                    ("unit", field.UnitConfig?.DefaultUnit ?? category.Units[0].Symbol),
                    ("baseUnit", category.BaseUnit));
            case "boolean": return field.DefaultValue == BdJson.True;
            case "number" or "stepper" or "star_rating": return 0;
            // Start where the thumb is drawn (seeding 0 under a higher minimum
            // submitted a value the visitor never chose).
            case "slider": return field.SliderConfig?.Min ?? 0;
            // 0 is a real answer (😞): an unanswered rating stays unset.
            case "happiness_rating": return null;
            case "date_range": return BdJson.Object(("start", ""), ("end", ""));
            case "time_picker":
                return field.TimeConfig?.Mode switch
                {
                    "time_block" => BdJson.Object(("start", ""), ("end", "")),
                    "appointment" => BdJson.Object(("date", ""), ("time", "")),
                    _ => "",
                };
            default: return field.DefaultValue as BdJson.Str ?? BdJson.Of("");
        }
    }

    /// <summary>
    /// The wire payload: values re-keyed by each field's published output key,
    /// repeaters remapped per entry, names normalized. Hidden references never
    /// travel (the server would reject them as unknown keys).
    /// </summary>
    public static IReadOnlyDictionary<string, BdJson> ToSubmissionPayload(
        IReadOnlyList<BdFormField> fields, IReadOnlyDictionary<string, BdJson> data)
    {
        var all = FieldsById(fields);
        OrderedDictionary<string, BdJson> Remap(IReadOnlyList<BdFormField> scope, IReadOnlyDictionary<string, BdJson> answers)
        {
            var byId = FlattenValueFields(scope);
            var payload = new OrderedDictionary<string, BdJson>();
            foreach (var (id, answer) in answers)
            {
                if (all.TryGetValue(id, out var known) && BdFieldType.IsLayoutOnly(known.Type)) continue;
                if (!byId.TryGetValue(id, out var field))
                {
                    payload[id] = answer;
                    continue;
                }

                payload[field.SubmissionKey] = field.Type switch
                {
                    "multi_populator" when answer.ArrayValue is { } entries => BdJson.List(entries.Select(entry =>
                        entry.ObjectValue is { } values ? new BdJson.Obj(Remap(field.Children ?? [], values)) : entry)),
                    "name" => NormalizeNameValue(answer),
                    _ => answer,
                };
            }

            return payload;
        }

        return Remap(fields, data);
    }

    internal static IReadOnlyDictionary<string, BdFormField> FlattenValueFields(IReadOnlyList<BdFormField> fields)
    {
        var byId = new OrderedDictionary<string, BdFormField>();
        void Walk(IReadOnlyList<BdFormField> nodes)
        {
            foreach (var field in nodes)
            {
                if (!BdFieldType.IsStaticOrLayout(field.Type) || field.Type == "stepper") byId[field.Id] = field;
                if (field.Type != "multi_populator" && field.Children is not null) Walk(field.Children);
            }
        }

        Walk(fields);
        return byId;
    }

    // Formatting helpers

    /// <summary>
    /// <c>(555) 123-4567</c> as the visitor types; <c>+44 207 946 0958</c> when
    /// international. Same as the web renderer's.
    /// </summary>
    public static string FormatPhone(string input, bool international)
    {
        var d = Digits(input);
        if (international)
        {
            var groups = string.Join(' ', d.Take(15).Chunk(3).Select(group => new string(group)));
            return (input.TrimStart(' ').StartsWith('+') ? "+" : "") + groups;
        }

        return d.Length switch
        {
            <= 3 => d,
            <= 6 => $"({d[..3]}) {d[3..]}",
            _ => $"({d[..3]}) {d[3..6]}-{d[6..Math.Min(10, d.Length)]}",
        };
    }

    /// <summary>A table cell in a <c>check</c> column: <c>yes</c> (✓), <c>no</c> (–), or <c>text</c>, its own words.</summary>
    public static string TableCheckState(string cell) => BdJS.Lower(BdJS.Trim(cell)) switch
    {
        "yes" or "y" or "true" or "1" or "x" or "✓" or "✔" or "check" => "yes",
        "no" or "n" or "false" or "0" or "-" or "–" or "—" or "" => "no",
        _ => "text",
    };

    /// <summary>Only http(s) links leave the form. Returns the trimmed link, or null.</summary>
    public static string? SafeHttpUrl(string? raw)
    {
        var link = BdJS.Trim(raw ?? "");
        return !link.Any(char.IsWhiteSpace)
            && Uri.TryCreate(link, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
                ? link
                : null;
    }

    // Whole-tree value validation

    /// <summary>
    /// Every visible, answered field whose value doesn't conform, walking the
    /// tree the way the required walk does (hidden blocks and pages are
    /// skipped; each repeater entry is checked field by field, so the error
    /// lands on the entry's own field rather than on the repeater).
    /// </summary>
    public static IReadOnlyList<BdInvalidField> FindInvalidValues(
        IReadOnlyList<BdFormField> fields, IReadOnlyDictionary<string, BdJson> data, BdMatchResolver? resolveMatch = null)
    {
        var invalid = new List<BdInvalidField>();
        WalkValues(fields, WithDerivedFieldValues(fields, DeriveReferenceValues(fields, data)), "", resolveMatch, invalid);
        return invalid;
    }

    private static void WalkValues(
        IReadOnlyList<BdFormField> nodes,
        IReadOnlyDictionary<string, BdJson> scope,
        string prefix,
        BdMatchResolver? resolveMatch,
        List<BdInvalidField> invalid)
    {
        var resolve = Resolver(scope, resolveMatch);
        foreach (var field in nodes)
        {
            var children = field.Children ?? [];
            var value = scope.GetValueOrDefault(field.Id);
            if (BdFieldType.IsContainer(field.Type))
            {
                if (IsNodeVisible(field, resolve)) WalkValues(children, scope, prefix, resolveMatch, invalid);
            }
            else if (field.Type == "multi_populator")
            {
                var entries = value?.ArrayValue ?? [];
                if (entries.Count > Math.Min(field.PopulatorConfig?.MaxInstances ?? 10, MaxArrayLength))
                {
                    invalid.Add(new BdInvalidField(field.Id, field.Label, prefix + field.Id, "max"));
                }

                foreach (var (index, entry) in entries.Index())
                {
                    if (entry.ObjectValue is not { } answers) continue;
                    WalkValues(children, answers, $"{prefix}{field.Id}[{index}].", resolveMatch, invalid);
                }
            }
            else if (!BdFieldType.IsLayoutOnly(field.Type) && field.Type != "calculation" && !IsPendingUpload(value)
                && (ValidateValue(field, value) ?? ClientOnlyRule(field, value)) is { } reason)
            {
                invalid.Add(new BdInvalidField(field.Id, field.Label, prefix + field.Id, reason));
            }
        }
    }

    /// <summary>Checks the server doesn't make but a visitor should hear about: a range that ends before it starts.</summary>
    internal static string? ClientOnlyRule(BdFormField field, BdJson? value)
    {
        if (value?["start"]?.StringValue is not { Length: > 0 } start || value["end"]?.StringValue is not { Length: > 0 } end)
        {
            return null;
        }

        var order = string.CompareOrdinal(end, start);
        return field.Type switch
        {
            "date_range" when order < 0 => "range_order",
            "date_range" when order == 0 && field.DateRangeConfig?.AllowSameDay == false => "range_same_day",
            "time_picker" when field.TimeConfig?.Mode == "time_block" && order <= 0 => "range_order",
            _ => null,
        };
    }

    // Uploads

    /// <summary>
    /// A picked file waiting for submit. Stored in the value tree as a
    /// placeholder object so required checks and file counts see it, and
    /// swapped for the uploaded file (or image URL) on submit.
    /// </summary>
    public static bool IsPendingUpload(BdJson? value) =>
        value?["pending"] == BdJson.True && value?["localId"]?.StringValue is not null;

    /// <summary>
    /// The author's allowed types, plus the formats phone cameras produce for
    /// them (HEIC photos, QuickTime video) so "images only" accepts a photo
    /// copied straight off a phone.
    /// </summary>
    public static IReadOnlyList<string> ExpandAllowedTypes(IReadOnlyList<string> allowed)
    {
        IEnumerable<string> types = allowed;
        if (allowed.Any(type => type.StartsWith("image/", StringComparison.Ordinal) && !type.Contains("heic", StringComparison.Ordinal)))
        {
            types = types.Concat(["image/heic", "image/heif", ".heic", ".heif"]);
        }

        if (allowed.Any(type => type.StartsWith("video/", StringComparison.Ordinal)))
        {
            types = types.Concat(["video/quicktime", ".mov"]);
        }

        return types.Distinct().ToList();
    }

    public static bool IsFileTypeAllowed(string name, string mimeType, IReadOnlyList<string>? allowed)
    {
        if (allowed is not { Count: > 0 }) return true;
        var type = mimeType.ToLowerInvariant();
        var dot = name.LastIndexOf('.');
        var extension = dot >= 0 ? name[dot..].ToLowerInvariant() : "";
        return ExpandAllowedTypes(allowed).Select(entry => entry.Trim().ToLowerInvariant()).Any(entry =>
            entry.Length > 0
            && (entry[0] == '.' ? extension == entry
                : entry.EndsWith("/*", StringComparison.Ordinal) ? type.StartsWith(entry[..^1], StringComparison.Ordinal)
                : type == entry));
    }

    /// <summary>Why a picked file is refused, or null. Same wording as the web renderer.</summary>
    public static string? FileProblem(string name, string mimeType, long size, IReadOnlyList<string>? allowed, double? maxMegabytes)
    {
        if (!IsFileTypeAllowed(name, mimeType, allowed)) return $"File type not allowed: {Or(mimeType, name)}";
        return maxMegabytes is { } max and > 0 && size > max * 1024 * 1024
            ? $"\"{name}\" exceeds the {BdJS.String(max)} MB limit."
            : null;
    }

    /// <summary>At most this many files across every file field in one submission.</summary>
    public const int FormWideMaxFiles = 5;

    // Autofill

    private static readonly (Regex Pattern, string Token)[] AutofillRules = new (string Pattern, string Token)[]
    {
        (@"first[\s_-]?name|given[\s_-]?name", "given-name"),
        (@"last[\s_-]?name|family[\s_-]?name|surname", "family-name"),
        (@"full[\s_-]?name|your[\s_-]?name|^name$|contact[\s_-]?name", "name"),
        (@"company|organi[sz]ation|business[\s_-]?name|employer", "organization"),
        (@"job[\s_-]?title|position|occupation", "organization-title"),
        (@"web[\s_-]?site|homepage|\burl\b", "url"),
        (@"address[\s_-]?line[\s_-]?2|apartment|\bapt\b|\bsuite\b|\bunit\b", "address-line2"),
        (@"street|address[\s_-]?line[\s_-]?1|^address1?$|street[\s_-]?address", "street-address"),
        (@"\bcity\b|\btown\b", "address-level2"),
        (@"\bstate\b|province|region", "address-level1"),
        (@"\bzip\b|postal|post[\s_-]?code", "postal-code"),
        (@"\bcountry\b", "country-name"),
        (@"birth|\bdob\b", "bday"),
        (@"work[\s_-]?phone|office[\s_-]?phone|company[\s_-]?phone|mobile|cell", "tel"),
    }.Select(rule => (new Regex(rule.Pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), rule.Token)).ToArray();

    /// <summary>
    /// The autofill token (HTML <c>autocomplete</c> vocabulary) a field should
    /// advertise: the author's explicit one, else one inferred from its type,
    /// key and label. A screen can use it to pick an input scope.
    /// </summary>
    public static string? AutocompleteToken(BdFormField field)
    {
        if (field.Autocomplete is { Length: > 0 } chosen) return chosen;
        return field.Type switch
        {
            "email" => "email",
            "phone" => "tel",
            "url" => "url",
            _ => AutofillRules.FirstOrDefault(rule => rule.Pattern.IsMatch($"{field.Key} {field.Label}")).Token,
        };
    }

    // Search

    /// <summary>US states and DC as (name, abbreviation), for an address's state picker.</summary>
    public static IReadOnlyList<(string Name, string Abbreviation)> UsStates => FormsData.UsStates;

    /// <summary>Past this many options a dropdown grows a search box.</summary>
    public const int SearchableThreshold = 10;

    public static bool ShouldSearch(int optionCount, string? display) =>
        display == "combobox" || optionCount > SearchableThreshold;
}
