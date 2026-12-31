using System.Text.Json;

namespace BusinessDash.Forms;

/// <summary>
/// What a quiz asks of BD, for <see cref="BdQuizController"/>. Leave a step
/// null where the quiz has none. <see cref="BdQuizzes"/> makes these; an app
/// can supply its own (a test double, its own server).
/// </summary>
public sealed class BdQuizBackend
{
    public Func<CancellationToken, Task<BdQuizStartInfo>>? Start { get; init; }
    public Func<IReadOnlyDictionary<string, BdJson>, CancellationToken, Task>? SaveDraft { get; init; }

    /// <summary>(field id, answer) → its verdict.</summary>
    public Func<string, BdJson, CancellationToken, Task<BdQuizQuestionResult>>? LockAnswer { get; init; }

    /// <summary>Finish. The ids are the questions this run asked: all, or a practice run's subset.</summary>
    public required Func<IReadOnlyDictionary<string, BdJson>, IReadOnlyList<string>, CancellationToken, Task<BdQuizCompletion>> Submit { get; init; }
}

/// <summary>An invited quiz, as its taker's page shows it.</summary>
public sealed class BdQuizInvitation : IBdQuizInvitationPageInfo
{
    /// <exception cref="JsonException">An answered question's result isn't one.</exception>
    internal BdQuizInvitation(BdJson raw)
    {
        Raw = raw;
        LockedResults = raw["lockedResults"]?.ArrayValue?.Select(FormsJson.Read<BdQuizQuestionResult>).ToList() ?? [];
        Attempt = FormsJson.NotNull(raw["attempt"]) is { } attempt ? FormsJson.Read<BdQuizCompletion>(attempt) : null;
        Fields = BdFormField.ListFrom(raw["fields"]) ?? [];
    }

    public BdJson Raw { get; }
    public IReadOnlyList<BdFormField> Fields { get; }
    public IReadOnlyList<BdQuizQuestionResult> LockedResults { get; }
    public BdQuizCompletion? Attempt { get; }

    private string Text(string key, string fallback = "") => Raw[key]?.StringValue ?? fallback;
    private bool Flag(string key) => Raw[key] == BdJson.True;

    public string Id => Text("id");
    public string QuizId => Text("quizId");
    public string Name => Text("name");
    public string Description => Text("description");
    public string? Competency => Raw["competency"]?.StringValue;
    public double? EstimatedMinutes => Raw["estimatedMinutes"]?.DoubleValue;
    public double? TimeLimitMinutes => Raw["timeLimitMinutes"]?.DoubleValue;
    public bool RequireAuthentication => Flag("requireAuthentication");
    public string AuthenticationStatus => Text("authenticationStatus", "not_required");
    public string RecipientEmailHint => Text("recipientEmailHint");
    public string? RecipientName => Raw["recipientName"]?.StringValue;
    public string Status => Text("status", "pending");
    public bool Expired => Flag("expired");
    public bool Active => Raw["active"] != BdJson.False;

    /// <summary>Engine options for this invitation. The seed is the invitation, so opening it again never reorders.</summary>
    public BdQuizOptions Options(string? signInHref = null, BdQuizWords? words = null) => BdQuizzes.Taking(Raw, Fields) with
    {
        ShowScore = Raw["showScore"] != BdJson.False,
        ResultsLocked = Flag("resultsRequireAccount") && !Flag("resultsUnlocked"),
        SignInHref = signInHref,
        Seed = Id,
        Local = false,
        CanRestart = false,
        Words = words ?? new BdQuizWords(),
    };

    /// <summary>Where it was left: locked answers, the clock, a finished attempt.</summary>
    public BdQuizInitial Initial() => new(
        Raw["lockedAnswers"]?.ObjectValue,
        LockedResults,
        Attempt,
        Raw["startedAt"],
        Raw["deadlineAt"],
        Raw["serverNow"]?.DoubleValue);
}

/// <summary>A quiz the business lets its apps and sites run as practice.</summary>
public sealed class BdPracticeQuiz : IBdQuizPageInfo
{
    internal BdPracticeQuiz(BdJson raw)
    {
        Raw = raw;
        Fields = BdFormField.ListFrom(raw["fields"]) ?? [];
    }

    public BdJson Raw { get; }
    public IReadOnlyList<BdFormField> Fields { get; }
    public string QuizId => Raw["quizId"]?.StringValue ?? "";
    public string Slug => Raw["slug"]?.StringValue ?? "";
    public string Name => Raw["name"]?.StringValue ?? "";
    public string Description => Raw["description"]?.StringValue ?? "";
    public string? Competency => Raw["competency"]?.StringValue;
    public double? EstimatedMinutes => Raw["estimatedMinutes"]?.DoubleValue;
    public double? TimeLimitMinutes => Raw["timeLimitMinutes"]?.DoubleValue;

    /// <summary>
    /// Engine options: graded by BD (the app never sees answer keys) but run
    /// like a local quiz: the clock pauses on a verdict, it can be retaken, and
    /// a limit asks a subset. A new order each run unless a seed pins one.
    /// </summary>
    public BdQuizOptions Options(string? seed = null, int? questionLimit = null, BdQuizWords? words = null) =>
        BdQuizzes.Taking(Raw, Fields) with
        {
            Seed = seed,
            QuestionLimit = questionLimit,
            Local = true,
            CanRestart = true,
            Words = words ?? new BdQuizWords(),
        };
}

/// <summary>
/// BD's quiz routes, with the app's publishable key and, for invitations that
/// need the invited account, the signed-in customer's session token.
/// </summary>
public sealed class BdQuizzes(BdClient client, string? sessionToken = null)
{
    private readonly FormsTransport _transport = new(client, sessionToken);

    /// <summary>What an invitation and a practice quiz say the same way.</summary>
    internal static BdQuizOptions Taking(BdJson raw, IReadOnlyList<BdFormField> fields)
    {
        var quiz = raw["settings"]?["quiz"];
        return new BdQuizOptions
        {
            Fields = fields,
            QuestionFieldIds = raw["questionFieldIds"]?.StringArray ?? [],
            FeedbackMode = raw["feedbackMode"]?.StringValue == "immediate" ? BdQuizFeedbackMode.Immediate : BdQuizFeedbackMode.End,
            PassingScore = raw["passingScore"]?.DoubleValue,
            ShowTimer = raw["showTimer"] == BdJson.True,
            TimeLimitMinutes = raw["timeLimitMinutes"]?.DoubleValue,
            ShuffleChoices = quiz?["shuffleChoices"] == BdJson.True,
            ShuffleQuestions = quiz?["shuffleQuestions"] == BdJson.True,
            AllowDontKnow = quiz?["allowDontKnow"] == BdJson.True,
        };
    }

    // Each part is one segment, slashes and all (encodeURIComponent).
    private Task<FormsReply> SendAsync(HttpMethod method, BdJson? body, CancellationToken cancel, params string[] path) =>
        _transport.SendAsync(method, $"quizzes/{string.Join('/', path.Select(Uri.EscapeDataString))}", body, cancel: cancel);

    public async Task<BdQuizInvitation> InvitationAsync(string token, CancellationToken cancel = default)
    {
        var reply = await SendAsync(HttpMethod.Get, null, cancel, "invitations", token).ConfigureAwait(false);
        try
        {
            return new BdQuizInvitation(reply.Required());
        }
        catch (JsonException error)
        {
            throw new BdFormsException(reply.Status, "BD sent an answer this app couldn't read.", error);
        }
    }

    public async Task<BdPracticeQuiz> PracticeAsync(string slug, CancellationToken cancel = default) =>
        new((await SendAsync(HttpMethod.Get, null, cancel, slug).ConfigureAwait(false)).Required());

    private sealed record Locked(BdQuizQuestionResult Result);

    private static BdJson Answer(string fieldId, BdJson answer) => BdJson.Object(("fieldId", fieldId), ("answer", answer));

    /// <summary>BD's side of an invited quiz.</summary>
    public BdQuizBackend InvitationBackend(string token) => new()
    {
        Start = async cancel =>
            (await SendAsync(HttpMethod.Post, null, cancel, "invitations", token, "start").ConfigureAwait(false)).Read<BdQuizStartInfo>(),
        SaveDraft = async (answers, cancel) =>
            (await SendAsync(HttpMethod.Post, BdJson.Object(("answers", new BdJson.Obj(answers))), cancel, "invitations", token, "draft")
                .ConfigureAwait(false)).Required(),
        LockAnswer = async (fieldId, answer, cancel) =>
            (await SendAsync(HttpMethod.Post, Answer(fieldId, answer), cancel, "invitations", token, "lock")
                .ConfigureAwait(false)).Read<Locked>().Result,
        Submit = async (answers, _, cancel) =>
            (await SendAsync(HttpMethod.Post, BdJson.Object(("answers", new BdJson.Obj(answers))), cancel, "invitations", token, "submit")
                .ConfigureAwait(false)).Read<BdQuizCompletion>(),
    };

    /// <summary>BD's side of a practice run: graded there, never recorded.</summary>
    public BdQuizBackend PracticeBackend(string slug) => new()
    {
        LockAnswer = async (fieldId, answer, cancel) =>
            (await SendAsync(HttpMethod.Post, Answer(fieldId, answer), cancel, slug, "check")
                .ConfigureAwait(false)).Read<BdQuizQuestionResult>(),
        Submit = async (answers, ids, cancel) =>
            (await SendAsync(
                HttpMethod.Post,
                BdJson.Object(("answers", new BdJson.Obj(answers)), ("questionFieldIds", BdJson.List(ids))),
                cancel, slug, "score").ConfigureAwait(false)).Read<BdQuizCompletion>(),
    };
}
