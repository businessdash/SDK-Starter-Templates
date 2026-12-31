using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace BusinessDash.Forms;

/// <summary>A question's verdict. An unknown one reads as <see cref="Incorrect"/>, as the web shows it.</summary>
public enum BdQuizQuestionStatus
{
    Correct,
    PartiallyCorrect,
    Incorrect,
    PendingAi,
    Unscored,
}

internal sealed class BdQuizQuestionStatusConverter : JsonConverter<BdQuizQuestionStatus>
{
    internal static string Name(BdQuizQuestionStatus status) => JsonNamingPolicy.SnakeCaseLower.ConvertName(status.ToString());

    public override BdQuizQuestionStatus Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var name = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
        foreach (var status in Enum.GetValues<BdQuizQuestionStatus>())
        {
            if (Name(status) == name) return status;
        }

        return BdQuizQuestionStatus.Incorrect;
    }

    public override void Write(Utf8JsonWriter writer, BdQuizQuestionStatus value, JsonSerializerOptions options) =>
        writer.WriteStringValue(Name(value));
}

public sealed record BdQuizOptionExplanation(string OptionId, string Option, bool Accepted, string? Explanation = null);

/// <param name="Outcome"><c>correct</c>, <c>partially_correct</c> or <c>incorrect</c>.</param>
public sealed record BdQuizQuestionRationale(
    string Outcome,
    string? Explanation = null,
    IReadOnlyList<BdQuizOptionExplanation>? SelectedOptions = null,
    IReadOnlyList<BdQuizOptionExplanation>? OptionExplanations = null);

/// <param name="AccuracyPercent">Null while a free-text answer waits for AI review.</param>
/// <param name="CorrectAnswers">Revealed only once an answer is locked or the quiz is submitted.</param>
public sealed record BdQuizQuestionResult(
    string FieldId,
    string Label,
    BdQuizQuestionStatus Status,
    double PointsPossible,
    double PointsEarned,
    BdJson? Answer = null,
    double? AccuracyPercent = null,
    double? PassingGrade = null,
    double? CorrectThreshold = null,
    double? PartiallyCorrectThreshold = null,
    bool? Passed = null,
    IReadOnlyList<string>? CorrectAnswers = null,
    BdQuizQuestionRationale? Rationale = null,
    string? Reason = null,
    BdQuizQuestionResult.Review? Validation = null)
{
    public sealed record Review(string Source, double? Confidence = null, string? Rationale = null);
}

/// <summary>A scored submission.</summary>
/// <param name="Status"><c>scored</c> or <c>pending_ai_review</c>.</param>
public sealed record BdQuizScore(
    string Status,
    IReadOnlyList<BdQuizQuestionResult> Results,
    double PointsEarned,
    double PointsPossible,
    double? ScorePercent,
    double ProvisionalScorePercent,
    bool? Passed);

/// <summary>The answer key on a question field (<c>quizAnswerKey</c>), as received.</summary>
internal sealed class BdQuizAnswerKey
{
    internal sealed class Accepted(BdJson json)
    {
        /// <summary>The key had <c>text</c> (an open answer), whatever its value.</summary>
        internal bool HasText { get; } = json["text"] is not null;
        internal string? Text { get; } = json["text"]?.StringValue;
        internal string? OptionId { get; } = json["option_id"]?.StringValue;
        internal bool ValidateWithAi { get; } = json["validate_with_ai"] == BdJson.True;
    }

    private BdQuizAnswerKey(BdJson json)
    {
        var rationale = json["rationale"];
        AcceptedAnswers =
        [
            .. new[] { json["answer"] }.OfType<BdJson>().Where(BdQuizScoring.Truthy).Select(answer => new Accepted(answer)),
            .. (json["additional_accepted_answers"]?.ArrayValue ?? []).Select(answer => new Accepted(answer)),
        ];
        NoWrongAnswer = BdQuizScoring.Truthy(json["no_wrong_answer"]);
        Reason = json["reason"]?.StringValue;
        WhyRight = BdQuizScoring.Clean(rationale?["why_right"]?.StringValue ?? Reason);
        WhyWrong = BdQuizScoring.Clean(rationale?["why_wrong"]?.StringValue);
        WhyWrongByOption = rationale?["why_wrong_by_option_id"];
        Points = json["points"]?.DoubleValue;
        PassingGrade = json["passing_grade"]?.DoubleValue;
        CorrectThreshold = json["correct_threshold"]?.DoubleValue;
        PartialThreshold = json["partially_correct_threshold"]?.DoubleValue;
    }

    /// <summary>Null when the field isn't a graded question.</summary>
    internal static BdQuizAnswerKey? Of(BdFormField field) =>
        field.Raw["quizAnswerKey"] is { } key && BdQuizScoring.Truthy(key) ? new BdQuizAnswerKey(key) : null;

    internal IReadOnlyList<Accepted> AcceptedAnswers { get; }
    internal bool NoWrongAnswer { get; }
    internal string? Reason { get; }
    internal string? WhyRight { get; }
    internal string? WhyWrong { get; }
    internal BdJson? WhyWrongByOption { get; }
    internal double? Points { get; }
    internal double? PassingGrade { get; }
    internal double? CorrectThreshold { get; }
    internal double? PartialThreshold { get; }
}

/// <summary>
/// Quiz grading: answer keys, accepted answers, thresholds, rationale and the
/// deterministic score BD records for an attempt. A port of the TypeScript
/// forms-core's <c>quiz-scoring.ts</c>.
/// </summary>
/// <remarks>
/// In an app this grades local quizzes, ones whose fields carry their answer
/// keys. An invited quiz arrives without keys and BD grades every answer.
/// </remarks>
public static partial class BdQuizScoring
{
    public const double DefaultPassingGrade = 80;
    public const double DefaultCorrectThreshold = 85;
    public const double DefaultPartialThreshold = 50;

    /// <summary>Layout, display and payment nodes, never graded.</summary>
    private static bool IsQuestion(string type) => type is not (
        "title" or "subtitle" or "separator" or "flex_row" or "input_group" or "multi_populator" or
        "condition_block" or "or_condition" or "image" or "richtext" or "body_text" or "bullet_list" or
        "table" or "calculation" or "credit_card");

    [GeneratedRegex("<[^>]*>")]
    private static partial Regex Tags();

    [GeneratedRegex($"[{BdJS.WsClass}]+")]
    private static partial Regex Spaces();

    /// <summary>JavaScript truthiness of a JSON value.</summary>
    internal static bool Truthy(BdJson? value) => value switch
    {
        null => false,
        BdJson.Bool b => b.Value,
        BdJson.Num n => n.Value != 0 && !double.IsNaN(n.Value),
        BdJson.Str s => s.Value.Length > 0,
        _ => !value.IsNull,
    };

    internal static string StripTags(string text) => Tags().Replace(text, " ");

    private static bool IsBlank(BdJson? value) => value switch
    {
        BdJson.Arr list => list.Items.Count == 0,
        BdJson.Str text => BdJS.Trim(StripTags(text.Value)).Length == 0,
        _ => value is null || value.IsNull,
    };

    /// <summary>Tags stripped, whitespace collapsed, lower-cased: how answers compare.</summary>
    public static string NormalizedText(BdJson? value) =>
        BdJS.Lower(Spaces().Replace(BdJS.Trim(StripTags(BdJS.String(value))), " "));

    private static string NormalizedText(string? value) => NormalizedText(value is null ? null : BdJson.Of(value));

    /// <summary>The visible choices of an option question, in order.</summary>
    public static IReadOnlyList<string> OptionLabels(BdFormField field) => field.Type == "choice_cards"
        ? field.ChoiceConfig?.Options?.Select(option => option.Label).ToList() ?? []
        : field.Options ?? [];

    /// <summary>Stable ids of the options, in display order (graded quizzes only).</summary>
    private static List<string> OptionIds(BdFormField field) =>
        (field.Raw["quizOptionIds"]?.ArrayValue ?? []).Select(BdJS.String).ToList();

    internal static string? Clean(string? value)
    {
        var text = BdJS.Trim(value ?? "");
        return text.Length switch { 0 => null, > 2000 => text[..2000], _ => text };
    }

    /// <summary>The accepted answers' labels, attached only to locked or submitted results.</summary>
    public static IReadOnlyList<string> CorrectAnswers(BdFormField field)
    {
        if (BdQuizAnswerKey.Of(field) is not { } key) return [];
        if (key.NoWrongAnswer) return ["Any non-empty response"];
        var (labels, ids) = (OptionLabels(field), OptionIds(field));
        return key.AcceptedAnswers
            .Select(answer => answer.HasText || answer.OptionId is null
                ? Clean(answer.Text)
                : Clean(labels.ElementAtOrDefault(ids.IndexOf(answer.OptionId)) ?? answer.OptionId))
            .OfType<string>()
            .ToList();
    }

    private static List<(string Id, string Label)> SelectedOptions(BdFormField field, BdJson? value)
    {
        var (labels, ids) = (OptionLabels(field), OptionIds(field));
        var picked = new List<(string, string)>();
        foreach (var answer in value?.ArrayValue ?? [value ?? BdJson.Null])
        {
            var wanted = NormalizedText(answer);
            for (var i = 0; i < labels.Count; i++)
            {
                if (NormalizedText(labels[i]) != wanted && NormalizedText(ids.ElementAtOrDefault(i)) != wanted) continue;
                if (ids.ElementAtOrDefault(i) is { Length: > 0 } id && labels[i].Length > 0) picked.Add((id, labels[i]));
                break;
            }
        }

        return picked;
    }

    private static BdQuizQuestionRationale? Rationale(BdFormField field, BdQuizAnswerKey key, BdJson? value, string outcome)
    {
        var accepted = key.AcceptedAnswers.Select(answer => answer.OptionId).Where(id => !string.IsNullOrEmpty(id)).ToHashSet();
        BdQuizOptionExplanation Explain(string id, string label)
        {
            var right = accepted.Contains(id);
            var why = right ? key.WhyRight
                : key.WhyWrongByOption?[id]?.StringValue is { } own ? Clean(own) : key.WhyWrong;
            return new BdQuizOptionExplanation(id, label, right, why);
        }

        var selections = SelectedOptions(field, value).Select(option => Explain(option.Id, option.Label)).ToList();
        var explained = OptionLabels(field).Zip(OptionIds(field))
            .Where(option => option.Second.Length > 0)
            .Select(option => Explain(option.Second, option.First))
            .Where(option => option.Explanation is not null)
            .ToList();
        var explanation = IsBlank(value) || outcome == "correct"
            ? key.WhyRight
            : (selections.Count == 1 ? selections[0].Explanation : null) ?? key.WhyWrong;
        if (explanation is null && explained.Count == 0 && selections.All(option => option.Explanation is null)) return null;
        return new BdQuizQuestionRationale(
            outcome, explanation, selections.Count > 0 ? selections : null, explained.Count > 0 ? explained : null);
    }

    private static bool Matches(BdFormField field, BdQuizAnswerKey.Accepted accepted, BdJson? value)
    {
        if (string.IsNullOrEmpty(accepted.OptionId)) return NormalizedText(value) == NormalizedText(accepted.Text);
        var label = NormalizedText(OptionLabels(field).ElementAtOrDefault(OptionIds(field).IndexOf(accepted.OptionId)));
        var id = NormalizedText(accepted.OptionId);
        bool Hit(BdJson? item) => NormalizedText(item) is var text && (text == label || text == id);
        return value?.ArrayValue is { } items ? items.Any(Hit) : Hit(value);
    }

    /// <summary>Whether a result's accepted answers include this choice label.</summary>
    public static bool IsAcceptedLabel(BdQuizQuestionResult result, string label)
    {
        var wanted = NormalizedText(label);
        return (result.CorrectAnswers ?? []).Any(answer => NormalizedText(answer) == wanted);
    }

    private static bool ConditionMatches(BdFormField field, IReadOnlyDictionary<string, BdJson> data)
    {
        if (field.ConditionRule is not { FieldId: { Length: > 0 } source } rule) return true;
        var current = data.GetValueOrDefault(source);
        var clauses = rule.Clauses is { Count: > 0 } all
            ? all
            : [new BdConditionRule.Clause(rule.Operator ?? "eq", rule.Value)];
        return clauses.All(clause => (clause.Operator, Expected: clause.Value ?? "") switch
        {
            ("eq", var expected) => BdJS.String(current) == expected,
            ("neq", var expected) => BdJS.String(current) != expected,
            ("contains", var expected) => NormalizedText(current).Contains(NormalizedText(expected), StringComparison.Ordinal),
            ("gt", var expected) => BdJS.Number(current) > BdJS.Number(expected),
            ("lt", var expected) => BdJS.Number(current) < BdJS.Number(expected),
            ("is_empty", _) => IsBlank(current),
            ("is_not_empty", _) => !IsBlank(current),
            _ => true,
        });
    }

    private static double Within(double? value, double most, double fallback) =>
        value is { } n && double.IsFinite(n) ? Math.Clamp(n, 0, most) : fallback;

    private static BdQuizQuestionResult Grade(BdFormField field, BdJson? value, string id)
    {
        var label = field.Label.Length > 0 ? field.Label : "Untitled question";
        if (BdQuizAnswerKey.Of(field) is not { } key)
        {
            return new BdQuizQuestionResult(id, label, BdQuizQuestionStatus.Unscored, 0, 0, value);
        }

        var points = Within(key.Points, 1000, 1);
        var correctAt = Within(key.CorrectThreshold, 100, DefaultCorrectThreshold);
        var partialAt = Math.Min(correctAt, Within(key.PartialThreshold, 100, DefaultPartialThreshold));
        var passAt = Within(key.PassingGrade, 100, DefaultPassingGrade);
        var correct = key.NoWrongAnswer
            ? !IsBlank(value)
            : key.AcceptedAnswers.Any(answer => Matches(field, answer, value));
        // A free-text answer that a key lets AI judge waits only when it doesn't
        // already match an accepted answer exactly; BD grades those, never the app.
        var pending = !correct && !IsBlank(value) && key.AcceptedAnswers.Any(answer => answer.HasText && answer.ValidateWithAi);
        double? accuracy = pending ? null : correct ? 100 : 0;
        var status = accuracy switch
        {
            null => BdQuizQuestionStatus.PendingAi,
            { } n when n >= correctAt => BdQuizQuestionStatus.Correct,
            { } n when n >= partialAt => BdQuizQuestionStatus.PartiallyCorrect,
            _ => BdQuizQuestionStatus.Incorrect,
        };
        var answers = CorrectAnswers(field);
        return new BdQuizQuestionResult(
            id,
            label,
            status,
            points,
            points * ((accuracy ?? 0) / 100),
            value,
            accuracy,
            passAt,
            correctAt,
            partialAt,
            accuracy is { } a ? a >= passAt : null,
            answers.Count > 0 ? answers : null,
            pending ? null : Rationale(field, key, value, BdQuizQuestionStatusConverter.Name(status)),
            BdJS.Trim(key.Reason ?? "") is { Length: > 0 } reason ? reason : null);
    }

    /// <summary>Deterministically score a submission.</summary>
    public static BdQuizScore Score(
        IReadOnlyList<BdFormField> fields, IReadOnlyDictionary<string, BdJson> answers, double passingScore)
    {
        var results = new List<BdQuizQuestionResult>();
        void Walk(IReadOnlyList<BdFormField> nodes, IReadOnlyDictionary<string, BdJson> scope, string prefix)
        {
            foreach (var field in nodes)
            {
                var value = scope.GetValueOrDefault(field.Id);
                var children = field.Children ?? [];
                if (field.Type == "multi_populator")
                {
                    foreach (var (index, entry) in (value?.ArrayValue ?? []).Index())
                    {
                        if (entry.ObjectValue is { } inner) Walk(children, inner, $"{prefix}{field.Id}[{index}].");
                    }
                }
                else if (BdFieldType.IsContainer(field.Type))
                {
                    if (field.Type != "condition_block" || ConditionMatches(field, scope)) Walk(children, scope, prefix);
                }
                else if (IsQuestion(field.Type))
                {
                    results.Add(Grade(field, value, prefix + field.Id));
                }
            }
        }

        Walk(fields, answers, "");

        var scorable = results.Where(result => result.PointsPossible > 0).ToList();
        var possible = scorable.Sum(result => result.PointsPossible);
        var earned = scorable.Sum(result => result.PointsEarned);
        var provisional = possible == 0 ? 0 : earned / possible * 100;
        var pending = scorable.Any(result => result.Status == BdQuizQuestionStatus.PendingAi);
        return new BdQuizScore(
            pending ? "pending_ai_review" : "scored",
            results,
            earned,
            possible,
            pending ? null : provisional,
            provisional,
            pending ? null : provisional >= passingScore);
    }
}
