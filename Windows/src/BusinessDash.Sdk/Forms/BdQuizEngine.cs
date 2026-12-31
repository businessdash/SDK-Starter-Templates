using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace BusinessDash.Forms;

// Quizzes: the forms engine taking a graded assessment, a port of the
// TypeScript forms-core's `quiz.ts`. A BD quiz IS a form: its questions are
// ordinary fields carrying an answer key, and the quiz adds how it's taken:
// immediate or end-of-quiz feedback, an elapsed or countdown timer, choices and
// questions as written or in a seeded shuffle, "I don't know", and results (or
// a thank-you, or "sign in to see your results").
//
// Everything here is pure: a BdQuizState in, a new one out, and BdQuizScreen
// turns it into exactly what a screen shows, texts included. BdQuizController
// adds the async parts and the WPF BdQuiz draws it. Times are epoch
// milliseconds, as in JavaScript.

public enum BdQuizFeedbackMode
{
    /// <summary>Every verdict shows after the whole quiz is submitted.</summary>
    End,

    /// <summary>Each answer locks and its verdict shows before moving on.</summary>
    Immediate,
}

public enum BdQuizLayout
{
    /// <summary>One question at a time.</summary>
    Single,

    /// <summary>Every question on one page (end feedback only).</summary>
    All,
}

/// <summary>How a quiz is shown and taken.</summary>
public sealed record BdQuizOptions
{
    /// <summary>The quiz's fields: the question document.</summary>
    public required IReadOnlyList<BdFormField> Fields { get; init; }

    /// <summary>Which fields are questions. Null: every field with an answer key.</summary>
    public IReadOnlyList<string>? QuestionFieldIds { get; init; }
    public BdQuizFeedbackMode FeedbackMode { get; init; }

    /// <summary>Percent needed to pass (local runs; BD decides for invited quizzes).</summary>
    public double? PassingScore { get; init; }
    public bool ShowTimer { get; init; }

    /// <summary>A countdown; the quiz submits itself at zero.</summary>
    public double? TimeLimitMinutes { get; init; }

    /// <summary>False is interview mode: the taker gets a thank-you, never a score.</summary>
    public bool ShowScore { get; init; } = true;

    /// <summary>Results wait for the invited account: show a sign-in prompt instead.</summary>
    public bool ResultsLocked { get; init; }

    /// <summary>Where that prompt sends the taker.</summary>
    public string? SignInHref { get; init; }
    public bool ShuffleChoices { get; init; }
    public bool ShuffleQuestions { get; init; }

    /// <summary>
    /// What the shuffle is built from: one taker, one order. An invitation uses
    /// its id. Null: a new order each time a local run starts.
    /// </summary>
    public string? Seed { get; init; }

    /// <summary>Local runs: ask only this many questions (after any shuffle).</summary>
    public int? QuestionLimit { get; init; }

    /// <summary>Offer "I don't know" on multiple-choice questions that aren't required.</summary>
    public bool AllowDontKnow { get; init; }
    public BdQuizLayout Layout { get; init; }

    /// <summary>Graded here: the fields carry answer keys (or a practice run).</summary>
    public bool? Local { get; init; }

    /// <summary>Offer "Retake" when it ends. Null: local runs can.</summary>
    public bool? CanRestart { get; init; }
    public BdQuizWords Words { get; init; } = new();

    /// <summary>Reads the TypeScript <c>QuizOptions</c> JSON (words aside), as leniently as it does.</summary>
    public static BdQuizOptions FromJson(BdJson json) => new()
    {
        Fields = BdFormField.ListFrom(json["fields"]) ?? [],
        QuestionFieldIds = json["questionFieldIds"]?.ArrayValue is null ? null : json["questionFieldIds"]!.StringArray,
        FeedbackMode = json["feedbackMode"]?.StringValue == "immediate" ? BdQuizFeedbackMode.Immediate : BdQuizFeedbackMode.End,
        PassingScore = json["passingScore"]?.DoubleValue,
        ShowTimer = json["showTimer"] == BdJson.True,
        TimeLimitMinutes = json["timeLimitMinutes"]?.DoubleValue,
        ShowScore = json["showScore"] != BdJson.False,
        ResultsLocked = json["resultsLocked"] == BdJson.True,
        SignInHref = json["signInHref"]?.StringValue,
        ShuffleChoices = json["shuffleChoices"] == BdJson.True,
        ShuffleQuestions = json["shuffleQuestions"] == BdJson.True,
        Seed = json["seed"]?.StringValue,
        QuestionLimit = json["questionLimit"]?.DoubleValue is { } limit && double.IsFinite(limit) ? (int)Math.Floor(limit) : null,
        AllowDontKnow = json["allowDontKnow"] == BdJson.True,
        Layout = json["layout"]?.StringValue == "all" ? BdQuizLayout.All : BdQuizLayout.Single,
        Local = json["local"]?.BoolValue,
        CanRestart = json["canRestart"]?.BoolValue,
    };
}

/// <summary><see cref="BdQuizOptions"/>, resolved: questions arranged, defaults filled in.</summary>
public sealed class BdQuizConfig(BdQuizOptions options, string seed)
{
    public bool Local { get; } = options.Local ?? false;
    public IReadOnlyList<BdFormField> Questions { get; } = BdQuizArrange.Questions(options, seed);
    public BdQuizFeedbackMode FeedbackMode { get; } = options.FeedbackMode;
    public double PassingScore { get; } =
        options.PassingScore is { } score && double.IsFinite(score) ? score : BdQuizScoring.DefaultPassingGrade;
    public int? TimeLimitMinutes { get; } = Limit(options);
    public bool TimerEnabled { get; } = options.ShowTimer || Limit(options) is not null;
    public bool ShowScore { get; } = options.ShowScore;
    public bool ResultsLocked { get; } = options.ResultsLocked;
    public string? SignInHref { get; } = options.SignInHref;
    public bool AllowDontKnow { get; } = options.AllowDontKnow;
    public BdQuizLayout Layout { get; } =
        options.FeedbackMode == BdQuizFeedbackMode.End ? options.Layout : BdQuizLayout.Single;
    public bool CanRestart { get; } = options.CanRestart ?? false;
    public BdQuizWords Words { get; } = options.Words;

    private static int? Limit(BdQuizOptions options) =>
        options.TimeLimitMinutes is { } minutes and > 0 && double.IsFinite(minutes) ? (int)Math.Floor(minutes) : null;

    internal BdFormField? Question(string id) => Questions.FirstOrDefault(field => field.Id == id);
}

/// <summary>Questions, choices and their order.</summary>
public static class BdQuizArrange
{
    /// <summary>Asked as multiple choice: lettered cards that can be shuffled.</summary>
    public static bool IsMultipleChoice(BdFormField field) =>
        field.Type is "radio" or "checkbox" or "multi_select" or "choice_cards" && BdQuizScoring.OptionLabels(field).Count > 0;

    /// <summary>Several answers may be picked.</summary>
    public static bool IsMultiSelect(BdFormField field) =>
        field.Type is "checkbox" or "multi_select" || (field.Type == "choice_cards" && field.ChoiceConfig?.Mode == "multi");

    /// <summary>A, B, C … Z, then 27, 28 …</summary>
    public static string ChoiceLetter(int index) =>
        index < 26 ? ((char)('A' + index)).ToString() : (index + 1).ToString(CultureInfo.InvariantCulture);

    /// <summary>The questions in document order: listed ids, or fields with answer keys.</summary>
    public static IReadOnlyList<BdFormField> QuestionFields(IReadOnlyList<BdFormField> fields, IReadOnlyList<string>? ids)
    {
        var questions = new List<BdFormField>();
        void Walk(IReadOnlyList<BdFormField> nodes)
        {
            foreach (var field in nodes)
            {
                if (field.Raw["id"]?.StringValue is { Length: > 0 } id
                    && (ids?.Contains(id) ?? BdQuizScoring.Truthy(field.Raw["quizAnswerKey"])))
                {
                    questions.Add(field);
                }

                if (field.Children is not null) Walk(field.Children);
            }
        }

        Walk(fields);
        return questions;
    }

    /// <summary>FNV-1a over the text's UTF-8 bytes: the shuffle's seed.</summary>
    public static uint SeedHash(string text)
    {
        var hash = 0x811C9DC5;
        foreach (var b in Encoding.UTF8.GetBytes(text)) hash = unchecked((hash ^ b) * 0x01000193);
        return hash;
    }

    /// <summary>
    /// A shuffled order of 0 to count − 1 (Fisher–Yates over mulberry32), the
    /// same for the same seed in every port.
    /// </summary>
    public static IReadOnlyList<int> SeededOrder(int count, string seed)
    {
        var order = Enumerable.Range(0, count).ToArray();
        var state = SeedHash(seed);
        uint Next()
        {
            unchecked
            {
                state += 0x6D2B79F5;
                var t = state;
                t = (t ^ (t >> 15)) * (t | 1);
                t ^= t + (t ^ (t >> 7)) * (t | 61);
                return t ^ (t >> 14);
            }
        }

        for (var i = count - 1; i > 0; i--)
        {
            var j = (int)(((ulong)Next() * (ulong)(i + 1)) >> 32);
            (order[i], order[j]) = (order[j], order[i]);
        }

        return order;
    }

    /// <summary>
    /// One question with its options shuffled: labels, card content and the
    /// grading ids move together, so answers still score the same. A question
    /// marked "keep these choices in order" stays as written.
    /// </summary>
    public static BdFormField ShuffledChoices(BdFormField field, string seed)
    {
        if (!IsMultipleChoice(field) || field.Raw["quizKeepChoiceOrder"] == BdJson.True) return field;
        var order = SeededOrder(BdQuizScoring.OptionLabels(field).Count, $"{seed}:{field.Id}");
        void Reorder(OrderedDictionary<string, BdJson> json, string key)
        {
            if (json.TryGetValue(key, out var list) && list.ArrayValue is { } items && items.Count == order.Count)
            {
                json[key] = BdJson.List(order.Select(i => items[i]));
            }
        }

        var raw = new OrderedDictionary<string, BdJson>(field.Raw.ObjectValue!);
        if (field.Type == "choice_cards" && field.Raw["choiceConfig"]?.ObjectValue is { } config)
        {
            var cards = new OrderedDictionary<string, BdJson>(config);
            Reorder(cards, "options");
            raw["choiceConfig"] = new BdJson.Obj(cards);
        }
        else
        {
            Reorder(raw, "options");
        }

        Reorder(raw, "quizOptionIds");
        return BdFormField.FromJson(new BdJson.Obj(raw));
    }

    /// <summary>A seed for a run that wasn't given one.</summary>
    public static string RandomSeed() => RandomNumberGenerator.GetHexString(16, lowercase: true);

    /// <summary>
    /// The questions as this taker gets them: picked, ordered (shuffled when
    /// asked), limited (local runs), with options shuffled when asked.
    /// </summary>
    internal static IReadOnlyList<BdFormField> Questions(BdQuizOptions options, string seed)
    {
        var written = QuestionFields(options.Fields, options.QuestionFieldIds);
        IEnumerable<BdFormField> questions = options.ShuffleQuestions
            ? SeededOrder(written.Count, $"{seed}:questions").Select(i => written[i])
            : written;
        if (options is { Local: true, QuestionLimit: { } limit and > 0 }) questions = questions.Take(limit);
        if (options.ShuffleChoices) questions = questions.Select(field => ShuffledChoices(field, seed));
        return questions.ToList();
    }
}

public enum BdQuizPending
{
    Start,
    Lock,
    Submit,
}

/// <summary>
/// A finished attempt as the taker sees it. The numbers are null when BD
/// withheld them (scores hidden, or results waiting for the invited account).
/// </summary>
/// <param name="Status"><c>scored</c> or <c>pending_ai_review</c>.</param>
/// <param name="SubmittedAt">An ISO string from BD, or epoch ms.</param>
public sealed record BdQuizCompletion(
    string Status,
    IReadOnlyList<BdQuizQuestionResult> Results,
    double? PointsEarned = null,
    double? PointsPossible = null,
    double? ScorePercent = null,
    double? ProvisionalScorePercent = null,
    bool? Passed = null,
    string? Id = null,
    BdJson? SubmittedAt = null,
    bool? TimedOut = null,
    double? DurationSeconds = null);

/// <summary>BD's answer to "start the clock". Times are ISO strings or epoch ms.</summary>
public sealed record BdQuizStartInfo(BdJson StartedAt, double ServerNow, BdJson? DeadlineAt = null);

/// <summary>What a resumed quiz already has (from BD's invitation, or a saved run).</summary>
public sealed record BdQuizInitial(
    IReadOnlyDictionary<string, BdJson>? Answers = null,
    IReadOnlyList<BdQuizQuestionResult>? Results = null,
    BdQuizCompletion? Completion = null,
    BdJson? StartedAt = null,
    BdJson? DeadlineAt = null,
    double? ServerNow = null,
    IReadOnlyList<string>? DontKnow = null);

/// <summary>Everything that changes while a quiz is taken. Never changes itself: each step makes a new one.</summary>
public sealed record BdQuizState
{
    /// <summary>The question on screen (single layout).</summary>
    public int Index { get; init; }
    public required IReadOnlyDictionary<string, BdJson> Answers { get; init; }

    /// <summary>Questions answered "I don't know".</summary>
    public required IReadOnlyList<string> DontKnow { get; init; }

    /// <summary>Locked answers' verdicts (immediate feedback), in question order.</summary>
    public required IReadOnlyList<BdQuizQuestionResult> Results { get; init; }

    /// <summary>Immediate feedback: the current question's verdict is on screen.</summary>
    public bool Revealed { get; init; }
    public BdQuizCompletion? Completion { get; init; }

    /// <summary>Server-clock ms.</summary>
    public double? StartedAt { get; init; }
    public double? DeadlineAt { get; init; }

    /// <summary>Server clock minus this device's clock, ms.</summary>
    public double ClockOffset { get; init; }

    /// <summary>Local runs: time verdicts have been on screen (the clock stops).</summary>
    public double PausedMs { get; init; }
    public double? RevealStartedAt { get; init; }
    public BdQuizPending? Pending { get; init; }
    public string? Error { get; init; }

    /// <summary>Field id → message, for required questions left empty.</summary>
    public required IReadOnlyDictionary<string, string> FieldErrors { get; init; }

    /// <summary>The deadline was reached and the quiz is (being) submitted.</summary>
    public bool TimeUp { get; init; }
}

/// <summary>
/// What <see cref="BdQuizEngine.Advance"/> asks of the host: a new state to
/// show, and an answer to lock or a set of answers to submit when there is one.
/// </summary>
public sealed record BdQuizStep(
    BdQuizState State,
    (string FieldId, BdJson Answer)? Lock = null,
    IReadOnlyDictionary<string, BdJson>? Submit = null);

/// <summary>Every step of taking a quiz.</summary>
public static class BdQuizEngine
{
    private static readonly IReadOnlyDictionary<string, string> NoErrors = new Dictionary<string, string>();

    /// <summary>Epoch ms from an ISO string or epoch ms; null when missing or bad.</summary>
    public static double? Timestamp(BdJson? value) => value switch
    {
        BdJson.Num n when double.IsFinite(n.Value) => n.Value,
        BdJson.Str s => BdDates.ParseInstant(s.Value),
        _ => null,
    };

    internal static BdQuizQuestionResult? Result(BdQuizState state, string fieldId) =>
        state.Results.FirstOrDefault(result => result.FieldId == fieldId);

    /// <summary>A fresh (or resumed) quiz. <paramref name="now"/> is this device's clock, epoch ms.</summary>
    public static BdQuizState InitialState(BdQuizConfig config, BdQuizInitial? initial, double now)
    {
        var results = initial?.Results ?? [];
        var open = config.Questions.Index().Where(q => results.All(result => result.FieldId != q.Item.Id)).ToList();
        var allLocked = config.Questions.Count > 0 && open.Count == 0;
        return new BdQuizState
        {
            Index = allLocked ? config.Questions.Count - 1 : open.FirstOrDefault().Index,
            Answers = initial?.Answers ?? new Dictionary<string, BdJson>(),
            DontKnow = initial?.DontKnow ?? [],
            Results = results,
            Revealed = config.FeedbackMode == BdQuizFeedbackMode.Immediate && allLocked,
            Completion = initial?.Completion,
            StartedAt = Timestamp(initial?.StartedAt),
            DeadlineAt = Timestamp(initial?.DeadlineAt),
            ClockOffset = initial?.ServerNow - now ?? 0,
            FieldErrors = NoErrors,
        };
    }

    /// <summary>The server clock now.</summary>
    public static double Clock(BdQuizState state, double now) => now + state.ClockOffset;

    internal static bool Busy(BdQuizState state) => state.Pending is not null || state.Completion is not null;

    private static bool Fixed(BdQuizConfig config, BdQuizState state, string fieldId) =>
        Busy(state) || (config.FeedbackMode == BdQuizFeedbackMode.Immediate && Result(state, fieldId) is not null);

    private static BdJson EmptyAnswer(BdFormField field) => BdQuizArrange.IsMultiSelect(field) ? BdJson.EmptyList : BdJson.Of("");

    private static BdQuizState Answered(BdQuizState state, string fieldId, BdJson value) => state with
    {
        Answers = new OrderedDictionary<string, BdJson>(state.Answers) { [fieldId] = value },
        DontKnow = state.DontKnow.Where(id => id != fieldId).ToList(),
        FieldErrors = state.FieldErrors.Where(pair => pair.Key != fieldId).ToDictionary(),
        Error = null,
    };

    /// <summary>The taker answered (or changed) a question.</summary>
    public static BdQuizState SetAnswer(BdQuizConfig config, BdQuizState state, string fieldId, BdJson value) =>
        config.Question(fieldId) is null || Fixed(config, state, fieldId) ? state : Answered(state, fieldId, value);

    /// <summary>Whether "I don't know" is offered on this question.</summary>
    public static bool OffersDontKnow(BdQuizConfig config, BdFormField field) =>
        config.AllowDontKnow && BdQuizArrange.IsMultipleChoice(field) && !field.Required;

    /// <summary>"I don't know": the answer is left empty and marked as such.</summary>
    public static BdQuizState ChooseDontKnow(BdQuizConfig config, BdQuizState state, string fieldId)
    {
        if (config.Question(fieldId) is not { } field || !OffersDontKnow(config, field) || Fixed(config, state, fieldId)) return state;
        var next = Answered(state, fieldId, EmptyAnswer(field));
        return next with { DontKnow = [.. next.DontKnow, fieldId] };
    }

    /// <summary>Required questions in <paramref name="fields"/> left empty → field id → message.</summary>
    public static IReadOnlyDictionary<string, string> Missing(
        BdQuizConfig config, BdQuizState state, IEnumerable<BdFormField> fields) => fields
        .Where(field => field.Required && BdFormRules.IsEmpty(field, state.Answers.GetValueOrDefault(field.Id)))
        .DistinctBy(field => field.Id)
        .ToDictionary(
            field => field.Id,
            field => BdQuizWords.Fill(config.Words.Required, ("label", field.Label.Length > 0 ? field.Label : "This question")));

    /// <summary>
    /// The main button. Immediate: lock the answer, then move on (or finish).
    /// End, one at a time: next question (or submit). End, all: submit.
    /// </summary>
    public static BdQuizStep Advance(BdQuizConfig config, BdQuizState state, double now)
    {
        if (Busy(state) || (config.TimerEnabled && state.StartedAt is null)
            || config.Questions.ElementAtOrDefault(state.Index) is not { } question)
        {
            return new BdQuizStep(state);
        }

        var last = state.Index >= config.Questions.Count - 1;
        var immediate = config.FeedbackMode == BdQuizFeedbackMode.Immediate;
        if (immediate && state.Revealed)
        {
            var resumed = EndRevealPause(state, now);
            return last
                ? new BdQuizStep(resumed with { Pending = BdQuizPending.Submit, Error = null }, Submit: state.Answers)
                : new BdQuizStep(resumed with { Index = state.Index + 1, Revealed = false });
        }

        var errors = Missing(config, state, config.Layout == BdQuizLayout.All ? config.Questions : [question]);
        if (errors.Count > 0) return new BdQuizStep(state with { FieldErrors = errors });
        var clear = state with { Error = null, FieldErrors = NoErrors };
        if (immediate)
        {
            var answer = FormsJson.NotNull(state.Answers.GetValueOrDefault(question.Id)) ?? EmptyAnswer(question);
            return new BdQuizStep(clear with { Pending = BdQuizPending.Lock }, Lock: (question.Id, answer));
        }

        return config.Layout == BdQuizLayout.Single && !last
            ? new BdQuizStep(clear with { Index = state.Index + 1 })
            : new BdQuizStep(clear with { Pending = BdQuizPending.Submit }, Submit: state.Answers);
    }

    /// <summary>End feedback, one at a time: the previous question.</summary>
    public static BdQuizState Back(BdQuizConfig config, BdQuizState state) =>
        Busy(state) || config.FeedbackMode != BdQuizFeedbackMode.End || config.Layout != BdQuizLayout.Single || state.Index <= 0
            ? state
            : state with { Index = state.Index - 1, FieldErrors = NoErrors, Error = null };

    /// <summary>The clock was started (from BD, or a local start).</summary>
    public static BdQuizState Started(BdQuizState state, BdQuizStartInfo info, double now) => state with
    {
        Pending = null,
        Error = null,
        ClockOffset = info.ServerNow - now,
        StartedAt = Timestamp(info.StartedAt),
        DeadlineAt = Timestamp(info.DeadlineAt),
    };

    /// <summary>A local start: now, with the deadline the time limit sets.</summary>
    public static BdQuizStartInfo LocalStart(BdQuizConfig config, double now) =>
        new(now, now, config.TimeLimitMinutes is { } minutes ? now + minutes * 60_000.0 : null);

    /// <summary>A locked answer's verdict arrived: show it (and stop a local clock).</summary>
    public static BdQuizState Locked(
        BdQuizConfig config, BdQuizState state, string fieldId, BdJson answer, BdQuizQuestionResult result, double now) => state with
    {
        Pending = null,
        Error = null,
        Answers = new OrderedDictionary<string, BdJson>(state.Answers) { [fieldId] = answer },
        Results = [.. state.Results.Where(other => other.FieldId != fieldId), result],
        Revealed = true,
        RevealStartedAt = config.Local ? Clock(state, now) : state.RevealStartedAt,
    };

    private static double SinceReveal(BdQuizState state, double now) =>
        state.RevealStartedAt is { } since ? Math.Max(0, Clock(state, now) - since) : 0;

    /// <summary>The verdict is closing: a local clock runs again.</summary>
    private static BdQuizState EndRevealPause(BdQuizState state, double now) => state.RevealStartedAt is null
        ? state
        : state with { RevealStartedAt = null, PausedMs = state.PausedMs + SinceReveal(state, now) };

    public static BdQuizState Completed(BdQuizState state, BdQuizCompletion completion) =>
        state with { Pending = null, Error = null, Completion = completion };

    public static BdQuizState Failed(BdQuizState state, string message) => state with { Pending = null, Error = message };

    /// <summary>Whether a run ran out of time and how long it took (local runs).</summary>
    public static (bool TimedOut, double? DurationSeconds) LocalTiming(BdQuizState state, double now)
    {
        var clock = Clock(state, now);
        return (
            state.DeadlineAt is { } deadline && clock >= deadline + state.PausedMs,
            state.StartedAt is { } started ? Math.Max(0, BdJS.Round((clock - started) / 1000)) : null);
    }

    /// <summary>Grade a local run: every question, with timing.</summary>
    public static BdQuizCompletion LocalCompletion(
        BdQuizConfig config, BdQuizState state, IReadOnlyDictionary<string, BdJson> answers, double now)
    {
        var score = BdQuizScoring.Score(config.Questions, answers, config.PassingScore);
        var (timedOut, seconds) = LocalTiming(state, now);
        return new BdQuizCompletion(
            score.Status, score.Results, score.PointsEarned, score.PointsPossible, score.ScorePercent,
            score.ProvisionalScorePercent, score.Passed, TimedOut: timedOut, DurationSeconds: seconds);
    }

    /// <summary>Grade one question locally (immediate feedback, local run).</summary>
    public static BdQuizQuestionResult? LocalResult(BdQuizConfig config, string fieldId, BdJson answer) =>
        config.Question(fieldId) is { } field
            ? BdQuizScoring.Score([field], new Dictionary<string, BdJson> { [fieldId] = answer }, config.PassingScore)
                .Results.FirstOrDefault()
            : null;

    /// <summary>The deadline everything counts down to; a local run adds paused time.</summary>
    public static double? EffectiveDeadline(BdQuizConfig config, BdQuizState state, double now) =>
        config.Local ? state.DeadlineAt + state.PausedMs + SinceReveal(state, now) : state.DeadlineAt;

    /// <summary>Time's up: the host should submit now. True once, until <see cref="TimeUp"/> records it.</summary>
    public static bool DeadlinePassed(BdQuizConfig config, BdQuizState state, double now) =>
        !Busy(state) && !state.TimeUp && Clock(state, now) >= EffectiveDeadline(config, state, now);

    public static BdQuizState TimeUp(BdQuizState state) => state with { TimeUp = true, Pending = BdQuizPending.Submit, Error = null };

    // Display helpers

    /// <summary><c>m:ss</c>, or <c>h:mm:ss</c> from an hour.</summary>
    public static string DurationLabel(double totalSeconds)
    {
        var seconds = (long)Math.Max(0, Math.Floor(totalSeconds));
        var (hours, minutes, rest) = (seconds / 3600, seconds % 3600 / 60, seconds % 60);
        return hours > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{hours}:{minutes:00}:{rest:00}")
            : string.Create(CultureInfo.InvariantCulture, $"{minutes}:{rest:00}");
    }

    /// <summary>An answer as one line of text.</summary>
    public static string AnswerText(BdJson? value, BdQuizWords? words = null)
    {
        var w = words ?? new BdQuizWords();
        var text = value switch
        {
            BdJson.Arr list => string.Join(", ", list.Items.Select(item => AnswerText(item, w))),
            BdJson.Bool b => b.Value ? w.Yes : w.No,
            BdJson.Obj o => string.Join(", ", o.Fields.Values
                .Where(part => part is BdJson.Num || (part is BdJson.Str s && BdJS.Trim(s.Value).Length > 0))
                .Select(BdJS.String)),
            _ => BdJS.Trim(BdQuizScoring.StripTags(BdJS.String(value))),
        };
        return text.Length > 0 ? text : w.NoAnswer;
    }

    /// <summary>Whole percent, rounded half up.</summary>
    public static int Percent(double value) => (int)BdJS.Round(value);
}
