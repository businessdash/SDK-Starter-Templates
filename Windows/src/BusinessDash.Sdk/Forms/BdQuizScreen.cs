using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BusinessDash.Forms;

// Exactly what a quiz screen shows, texts included: the TypeScript forms-core's
// `QuizView`. The WPF BdQuiz draws it; a custom UI can draw it too.

public enum BdQuizTone
{
    Correct,
    Partial,
    Incorrect,
    Pending,
    Unscored,
    Unsure,
}

public enum BdQuizChoiceState
{
    Idle,
    Selected,
    Correct,
    Incorrect,
    Dimmed,
}

public sealed record BdQuizChoice(string Letter, string Label, bool Selected, BdQuizChoiceState State);

public sealed record BdQuizDontKnowChoice(string Label, bool Selected, BdQuizChoiceState State);

/// <summary>Writes a field as its id.</summary>
internal sealed class FieldIdConverter : JsonConverter<BdFormField>
{
    public override BdFormField Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        throw new NotSupportedException("A quiz screen is written, never read.");

    public override void Write(Utf8JsonWriter writer, BdFormField value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Id);
}

/// <param name="Number">1-based, in the order asked.</param>
/// <param name="Locked">The answer can't change (locked, or the quiz is busy).</param>
/// <param name="Choices">Lettered choices for multiple choice; null: show the field itself.</param>
public sealed record BdQuizQuestion(
    [property: JsonConverter(typeof(FieldIdConverter))] BdFormField Field,
    int Number,
    string Label,
    BdJson? Value,
    string? Error,
    bool Locked,
    IReadOnlyList<BdQuizChoice>? Choices,
    bool Multiple,
    BdQuizDontKnowChoice? DontKnow);

public sealed record BdQuizOptionNote(string Option, string Explanation);

/// <param name="Selected">Explanations for each picked option, when several were picked.</param>
public sealed record BdQuizFeedback(
    string FieldId,
    string Label,
    BdQuizFeedback.Verdict Badge,
    string? Accuracy,
    string AnswerLabel,
    string Answer,
    string AcceptedLabel,
    string? Accepted,
    string WhyLabel,
    string? Why,
    IReadOnlyList<BdQuizOptionNote> Selected,
    BdQuizFeedback.OtherChoices? Others)
{
    public sealed record Verdict(string Label, BdQuizTone Tone);

    public sealed record OtherChoices(string Label, IReadOnlyList<BdQuizOptionNote> Items);
}

/// <param name="Warning">A minute or less left.</param>
/// <param name="Progress">Percent of time left, for a bar; null without a countdown.</param>
public sealed record BdQuizTimer(
    string Label, string Value, int Seconds, bool Countdown, bool Warning, bool Paused, string PausedLabel, double? Progress);

public enum BdQuizActionId
{
    Start,
    Lock,
    Next,
    Back,
    Submit,
    Finish,
    Retake,
    SignIn,
}

public sealed record BdQuizAction(BdQuizActionId Id, string Label, bool Enabled, bool Primary, string? Href = null);

/// <summary>How a finished quiz reads.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(Results), "results")]
[JsonDerivedType(typeof(Submitted), "submitted")]
[JsonDerivedType(typeof(Locked), "locked")]
public abstract record BdQuizDone(string Eyebrow)
{
    /// <summary>Score, tally and per-question feedback.</summary>
    public sealed record Results(
        string Eyebrow, string Score, string? Tally, string Summary, string? Message, string? Timing, bool? Passed,
        IReadOnlyList<Item> Items) : BdQuizDone(Eyebrow);

    public sealed record Item(int Number, string Label, BdQuizTone Tone, BdQuizFeedback Feedback);

    /// <summary>Interview mode: a thank-you, never a score.</summary>
    public sealed record Submitted(string Eyebrow, string Title, string Body) : BdQuizDone(Eyebrow);

    /// <summary>Results wait for the invited account.</summary>
    public sealed record Locked(string Eyebrow, string Title, string Body) : BdQuizDone(Eyebrow);
}

public enum BdQuizPhase
{
    Empty,
    Ready,
    Question,
    All,
    Feedback,
    Done,
}

public sealed record BdQuizScreen
{
    /// <param name="Icon"><c>hourglass</c> (a countdown) or <c>clock</c> (elapsed time).</param>
    public sealed record ReadyCard(string Icon, string Title, string Body);

    public sealed record Position(
        [property: JsonPropertyName("position")] string Text, string? Note, double Percent);

    public BdQuizPhase Phase { get; init; }
    public string? Empty { get; init; }
    public ReadyCard? Ready { get; init; }
    public BdQuizTimer? Timer { get; init; }
    public Position? Progress { get; init; }

    /// <summary>End feedback: when answers and rationale appear.</summary>
    public string? Notice { get; init; }
    public IReadOnlyList<BdQuizQuestion> Questions { get; init; } = [];
    public BdQuizFeedback? Feedback { get; init; }
    public BdQuizDone? Done { get; init; }
    public IReadOnlyList<BdQuizAction> Actions { get; init; } = [];
    public string? Error { get; init; }
    public bool Busy { get; init; }

    private static string Text(int n) => n.ToString(CultureInfo.InvariantCulture);

    /// <summary>Exactly what the quiz screen shows now.</summary>
    public static BdQuizScreen Of(BdQuizConfig config, BdQuizState state, double now)
    {
        var w = config.Words;
        var idle = state.Pending is null;
        var count = config.Questions.Count;
        var screen = new BdQuizScreen { Error = state.Error, Busy = !idle };

        if (state.Completion is { } completion)
        {
            var done = Finished(config, state, completion);
            var locked = done is BdQuizDone.Locked;
            var actions = new List<BdQuizAction>();
            if (locked && config.SignInHref is not null)
            {
                actions.Add(new BdQuizAction(BdQuizActionId.SignIn, w.LockedAction, true, true, config.SignInHref));
            }

            if (config.CanRestart) actions.Add(new BdQuizAction(BdQuizActionId.Retake, w.Retake, true, !locked));
            return screen with { Phase = BdQuizPhase.Done, Done = done, Actions = actions };
        }

        if (count == 0) return screen with { Empty = w.Empty };

        if (config.TimerEnabled && state.StartedAt is null)
        {
            var body = config.TimeLimitMinutes switch
            {
                null => w.ReadyElapsed,
                1 => w.ReadyLimitOne,
                { } limit => BdQuizWords.Fill(w.ReadyLimitMany, ("minutes", Text(limit))),
            };
            var label = state.Pending == BdQuizPending.Start ? w.Starting : w.Start;
            return screen with
            {
                Phase = BdQuizPhase.Ready,
                Ready = new ReadyCard(config.TimeLimitMinutes is null ? "clock" : "hourglass", w.ReadyTitle, body),
                Actions = [new BdQuizAction(BdQuizActionId.Start, label, idle, true)],
            };
        }

        screen = screen with { Timer = TimerOf(config, state, now) };
        var submitting = state.Pending == BdQuizPending.Submit;
        var submit = new BdQuizAction(BdQuizActionId.Submit, submitting ? w.Submitting : w.Submit, idle, true);
        var notice = config.ShowScore ? w.EndNotice : w.EndNoticeHidden;

        if (config.Layout == BdQuizLayout.All)
        {
            var answered = config.Questions.Count(field =>
                !BdFormRules.IsEmpty(field, state.Answers.GetValueOrDefault(field.Id)) || state.DontKnow.Contains(field.Id));
            return screen with
            {
                Phase = BdQuizPhase.All,
                Progress = new Position(
                    BdQuizWords.Fill(w.AnsweredOf, ("answered", Text(answered)), ("total", Text(count))),
                    null,
                    (double)answered / count * 100),
                Notice = notice,
                Questions = config.Questions.Select((field, i) => QuestionOf(config, state, field, i)).ToList(),
                Actions = [submit],
            };
        }

        var question = config.Questions[Math.Clamp(state.Index, 0, count - 1)];
        var last = state.Index >= count - 1;
        var position = BdQuizWords.Fill(w.QuestionOf, ("number", Text(state.Index + 1)), ("total", Text(count)));
        screen = screen with
        {
            Phase = BdQuizPhase.Question,
            Questions = [QuestionOf(config, state, question, state.Index)],
        };

        if (config.FeedbackMode == BdQuizFeedbackMode.Immediate)
        {
            var result = state.Revealed ? BdQuizEngine.Result(state, question.Id) : null;
            var percent = (double)(state.Revealed ? state.Results.Count : state.Index) / count * 100;
            screen = screen with { Progress = new Position(position, w.LocksWhenChecked, Math.Max(percent, 4)) };
            if (result is null)
            {
                var check = state.Pending == BdQuizPending.Lock ? w.Checking : config.Local ? w.CheckAnswer : w.LockAnswer;
                return screen with { Actions = [new BdQuizAction(BdQuizActionId.Lock, check, idle, true)] };
            }

            var finish = config is { ShowScore: true, ResultsLocked: false } ? w.SeeResults : w.Finish;
            return screen with
            {
                Phase = BdQuizPhase.Feedback,
                Feedback = FeedbackOf(w, result, state.DontKnow.Contains(question.Id)),
                Actions =
                [
                    new BdQuizAction(
                        last ? BdQuizActionId.Finish : BdQuizActionId.Next,
                        submitting ? w.Submitting : last ? finish : w.NextQuestion,
                        idle,
                        true),
                ],
            };
        }

        var next = last ? submit : new BdQuizAction(BdQuizActionId.Next, w.Next, idle, true);
        return screen with
        {
            Progress = new Position(position, null, Math.Max((double)state.Index / count * 100, 4)),
            Notice = notice,
            Actions = state.Index > 0 ? [new BdQuizAction(BdQuizActionId.Back, w.Back, idle, false), next] : [next],
        };
    }

    /// <summary>One verdict as a feedback card.</summary>
    public static BdQuizFeedback FeedbackOf(BdQuizWords w, BdQuizQuestionResult result, bool dontKnow = false)
    {
        static List<BdQuizOptionNote> Notes(IEnumerable<BdQuizOptionExplanation>? options) => (options ?? [])
            .Where(option => option.Explanation is not null)
            .Select(option => new BdQuizOptionNote(option.Option, option.Explanation!))
            .ToList();
        var unanswered = BdJson.IsBlank(result.Answer) || result.Answer is BdJson.Arr { Items.Count: 0 };
        var picked = Notes(result.Rationale?.SelectedOptions);
        var others = Notes(result.Rationale?.OptionExplanations?.Where(option => !option.Accepted));
        var badge = result.Status switch
        {
            BdQuizQuestionStatus.Correct => new BdQuizFeedback.Verdict(w.Correct, BdQuizTone.Correct),
            _ when dontKnow => new BdQuizFeedback.Verdict(w.DontKnow, BdQuizTone.Unsure),
            BdQuizQuestionStatus.PartiallyCorrect => new BdQuizFeedback.Verdict(w.PartiallyCorrect, BdQuizTone.Partial),
            BdQuizQuestionStatus.PendingAi => new BdQuizFeedback.Verdict(w.PendingAi, BdQuizTone.Pending),
            BdQuizQuestionStatus.Unscored => new BdQuizFeedback.Verdict(w.Unscored, BdQuizTone.Unscored),
            _ => new BdQuizFeedback.Verdict(w.Incorrect, BdQuizTone.Incorrect),
        };
        return new BdQuizFeedback(
            result.FieldId,
            result.Label,
            badge,
            result.AccuracyPercent is { } accuracy
                ? BdQuizWords.Fill(w.Accurate, ("percent", Text(BdQuizEngine.Percent(accuracy))))
                : null,
            w.YourAnswer,
            dontKnow && unanswered ? w.DontKnow : BdQuizEngine.AnswerText(result.Answer, w),
            w.AcceptedAnswer,
            result.CorrectAnswers is { Count: > 0 } answers ? string.Join(" · ", answers) : null,
            unanswered ? w.WhyAccepted : w.Why,
            result.Rationale?.Explanation,
            picked.Count > 1 ? picked : [],
            others.Count > 0 ? new BdQuizFeedback.OtherChoices(w.WhyOthers, others) : null);
    }

    /// <summary>The timer as shown, or null when the quiz has none or hasn't started.</summary>
    private static BdQuizTimer? TimerOf(BdQuizConfig config, BdQuizState state, double now)
    {
        if (!config.TimerEnabled || state.StartedAt is not { } started) return null;
        var clock = BdQuizEngine.Clock(state, now);
        var deadline = BdQuizEngine.EffectiveDeadline(config, state, now);
        var seconds = (int)Math.Max(0, deadline is { } end ? Math.Ceiling((end - clock) / 1000) : Math.Floor((clock - started) / 1000));
        // Against the time allowed, not the stretched deadline: a local run's
        // pauses push the deadline out, and the bar holds still through them
        // instead of shrinking.
        var allowed = state.DeadlineAt - started;
        return new BdQuizTimer(
            deadline is null ? config.Words.ElapsedTime : config.Words.TimeRemaining,
            BdQuizEngine.DurationLabel(seconds),
            seconds,
            deadline is not null,
            deadline is not null && seconds <= 60,
            config.Local && deadline is not null && state.Revealed,
            config.Words.Paused,
            deadline is null ? null : allowed > 0 ? Math.Clamp((deadline.Value - clock) / allowed.Value * 100, 0, 100) : 0);
    }

    private static List<BdQuizChoice> ChoicesOf(BdFormField field, BdJson? value, BdQuizQuestionResult? result)
    {
        var picked = (value?.ArrayValue ?? [value ?? BdJson.Null]).Select(BdJS.String).ToHashSet();
        var scored = result?.CorrectAnswers is { Count: > 0 };
        return BdQuizScoring.OptionLabels(field).Select((label, index) =>
        {
            var selected = picked.Contains(label);
            var state = result is null ? selected ? BdQuizChoiceState.Selected : BdQuizChoiceState.Idle
                : scored && BdQuizScoring.IsAcceptedLabel(result, label) ? BdQuizChoiceState.Correct
                : !selected ? BdQuizChoiceState.Dimmed
                : scored ? BdQuizChoiceState.Incorrect : BdQuizChoiceState.Selected;
            return new BdQuizChoice(BdQuizArrange.ChoiceLetter(index), label, selected, state);
        }).ToList();
    }

    private static BdQuizQuestion QuestionOf(BdQuizConfig config, BdQuizState state, BdFormField field, int index)
    {
        var value = state.Answers.GetValueOrDefault(field.Id);
        var result = config.FeedbackMode == BdQuizFeedbackMode.Immediate ? BdQuizEngine.Result(state, field.Id) : null;
        var unsure = state.DontKnow.Contains(field.Id);
        var unsureState = (result, unsure) switch
        {
            (null, true) => BdQuizChoiceState.Selected,
            (null, false) => BdQuizChoiceState.Idle,
            (_, true) => BdQuizChoiceState.Incorrect,
            _ => BdQuizChoiceState.Dimmed,
        };
        return new BdQuizQuestion(
            field,
            index + 1,
            field.Label,
            value,
            state.FieldErrors.GetValueOrDefault(field.Id),
            result is not null || BdQuizEngine.Busy(state),
            BdQuizArrange.IsMultipleChoice(field) ? ChoicesOf(field, value, result) : null,
            BdQuizArrange.IsMultiSelect(field),
            BdQuizEngine.OffersDontKnow(config, field)
                ? new BdQuizDontKnowChoice(config.Words.DontKnow, unsure, unsureState)
                : null);
    }

    private static BdQuizDone Finished(BdQuizConfig config, BdQuizState state, BdQuizCompletion completion)
    {
        var w = config.Words;
        if (!config.ShowScore) return new BdQuizDone.Submitted(w.SubmittedEyebrow, w.SubmittedTitle, w.SubmittedBody);
        if (config.ResultsLocked) return new BdQuizDone.Locked(w.LockedEyebrow, w.LockedTitle, w.LockedBody);
        var score = BdQuizEngine.Percent(completion.ScorePercent ?? completion.ProvisionalScorePercent ?? 0);
        var scorable = completion.Results.Where(result => result.PointsPossible > 0).ToList();
        var correct = scorable.Count(result => result.Status == BdQuizQuestionStatus.Correct);
        var pending = completion.Status == "pending_ai_review";
        var ended = completion.TimedOut == true ? w.TimeLimitReached : w.Completed;
        var timing = completion.DurationSeconds is { } seconds
            ? BdQuizWords.Fill(w.InDuration, ("label", ended), ("duration", BdQuizEngine.DurationLabel(seconds)))
            : completion.TimedOut == true ? ended : null;
        var message = score switch
        {
            >= 90 => w.MessageExcellent,
            >= 75 => w.MessageSolid,
            >= 50 => w.MessageGettingThere,
            _ => w.MessageKeepGoing,
        };
        return new BdQuizDone.Results(
            w.ResultsEyebrow,
            $"{Text(score)}%",
            scorable.Count == 0 ? null : BdQuizWords.Fill(w.Tally, ("correct", Text(correct)), ("total", Text(scorable.Count))),
            pending ? w.Provisional : completion.Passed == true ? w.Passed : w.NotPassed,
            pending ? null : message,
            timing,
            completion.Passed,
            completion.Results.Select((result, index) =>
            {
                var card = FeedbackOf(w, result, state.DontKnow.Contains(result.FieldId));
                return new BdQuizDone.Item(index + 1, result.Label, card.Badge.Tone, card);
            }).ToList());
    }
}
