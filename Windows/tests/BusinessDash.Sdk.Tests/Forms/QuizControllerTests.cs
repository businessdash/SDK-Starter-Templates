using System.Net;
using BusinessDash.Forms;

namespace BusinessDash.Sdk.Tests.Forms;

public class QuizControllerTests
{
    /// <summary>A clock the test moves by hand.</summary>
    private sealed class Clock
    {
        private double _now = 1_767_225_600_000;

        internal void Advance(double seconds) => _now += seconds * 1000;

        internal BdQuizTiming Timing(int tickMs = 60_000, int draftMs = 60_000) =>
            new(() => _now, TimeSpan.FromMilliseconds(tickMs), TimeSpan.FromMilliseconds(draftMs));
    }

    private static readonly BdFormField Capital = BdFormField.FromJson("""
        {"id":"q_capital","type":"radio","label":"Capital of France?","required":true,
         "options":["Paris","Lyon","Nice"],"quizOptionIds":["o_paris","o_lyon","o_nice"],
         "quizAnswerKey":{"answer":{"option_id":"o_paris"},"rationale":{"why_right":"Since 987."}}}
        """);

    private static readonly BdFormField Ocean = BdFormField.FromJson("""
        {"id":"q_ocean","type":"text","label":"Largest ocean?",
         "quizAnswerKey":{"answer":{"text":"Pacific"},"additional_accepted_answers":[{"text":"The Pacific Ocean"}]}}
        """);

    private static readonly BdFormField Essay = BdFormField.FromJson("""
        {"id":"q_essay","type":"textarea","label":"Explain photosynthesis.",
         "quizAnswerKey":{"answer":{"text":"Plants turn light into energy.","validate_with_ai":true}}}
        """);

    private static readonly BdQuizCompletion Half = new("scored", [], 1, 2, 50, 50, false);

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 500 && !done(); i++) await Task.Delay(10);
        Assert.True(done(), "It never happened.");
    }

    [Fact]
    public async Task LocalImmediateRunLocksChecksAndFinishes()
    {
        using var quiz = new BdQuizController(new BdQuizOptions { Fields = [Capital, Ocean], FeedbackMode = BdQuizFeedbackMode.Immediate });
        var done = new List<BdQuizCompletion>();
        quiz.Done += (_, completion) => done.Add(completion);

        // Required: checking an empty answer shows the error.
        await quiz.AdvanceAsync();
        Assert.Equal("Capital of France? is required.", quiz.Screen.Questions[0].Error);

        quiz.Choose("q_capital", "Paris");
        await quiz.AdvanceAsync();
        Assert.Equal(BdQuizPhase.Feedback, quiz.Screen.Phase);
        Assert.Equal("Correct", quiz.Screen.Feedback?.Badge.Label);
        Assert.Equal(BdQuizChoiceState.Correct, quiz.Screen.Questions[0].Choices![0].State);
        // A locked answer can't change.
        quiz.Choose("q_capital", "Lyon");
        Assert.Equal("Paris", quiz.State.Answers["q_capital"].StringValue);

        await quiz.AdvanceAsync();
        quiz.SetAnswer("q_ocean", "  the pacific   ocean ");
        await quiz.AdvanceAsync();
        Assert.Equal("Correct", quiz.Screen.Feedback?.Badge.Label);
        Assert.Equal(BdQuizActionId.Finish, quiz.Screen.Actions[0].Id);

        await quiz.PerformAsync(BdQuizActionId.Finish);
        var results = Assert.IsType<BdQuizDone.Results>(quiz.Screen.Done);
        Assert.Equal("100%", results.Score);
        Assert.Equal("2 / 2 correct", results.Tally);
        Assert.Single(done);
        Assert.Equal(BdQuizActionId.Retake, Assert.Single(quiz.Screen.Actions).Id);
    }

    [Fact]
    public async Task CountdownSubmitsOnItsOwnAndKeepsAnswers()
    {
        var clock = new Clock();
        using var quiz = new BdQuizController(
            new BdQuizOptions { Fields = [Capital, Ocean], TimeLimitMinutes = 1 }, null, null, clock.Timing(tickMs: 20));
        Assert.Equal(BdQuizPhase.Ready, quiz.Screen.Phase);
        Assert.StartsWith("You have 1 minute.", quiz.Screen.Ready!.Body);
        await quiz.StartAsync();
        Assert.Equal("1:00", quiz.Screen.Timer?.Value);

        quiz.Choose("q_capital", "Paris");
        clock.Advance(30);
        await Until(() => quiz.Screen.Timer?.Value == "0:30");
        Assert.True(quiz.Screen.Timer!.Warning);

        // The quiz's own clock notices the deadline.
        clock.Advance(31);
        await Until(() => quiz.Screen.Phase == BdQuizPhase.Done);
        Assert.True(quiz.State.TimeUp);
        Assert.Equal("Time limit reached in 1:01", Assert.IsType<BdQuizDone.Results>(quiz.Screen.Done).Timing);
        Assert.Equal(
            [BdQuizQuestionStatus.Correct, BdQuizQuestionStatus.Incorrect],
            quiz.State.Completion!.Results.Select(result => result.Status));
    }

    [Fact]
    public void OpenAnswersMatchAlternativesOrWaitForAi()
    {
        var score = BdQuizScoring.Score(
            [Ocean, Essay],
            new Dictionary<string, BdJson> { ["q_ocean"] = "<b>Pacific</b>", ["q_essay"] = "Light makes sugar." },
            80);
        Assert.Equal([BdQuizQuestionStatus.Correct, BdQuizQuestionStatus.PendingAi], score.Results.Select(result => result.Status));
        Assert.Equal("pending_ai_review", score.Status);
        Assert.Null(score.ScorePercent);
        Assert.Equal(50, score.ProvisionalScorePercent);
    }

    [Fact]
    public async Task InvitedQuizUsesBdForEveryStep()
    {
        var log = new List<string>();
        IReadOnlyDictionary<string, BdJson>? sent = null;
        IReadOnlyList<string>? asked = null;
        var backend = new BdQuizBackend
        {
            Start = _ =>
            {
                log.Add("start");
                return Task.FromResult(new BdQuizStartInfo("2026-01-01T00:00:00.000Z", 1_767_225_600_000));
            },
            SaveDraft = (_, _) =>
            {
                log.Add("draft");
                return Task.CompletedTask;
            },
            Submit = (answers, ids, _) =>
            {
                log.Add("submit");
                (sent, asked) = (answers, ids);
                return Task.FromResult(Half);
            },
        };
        using var quiz = new BdQuizController(
            new BdQuizOptions { Fields = [Capital, Ocean], ShowTimer = true, Local = false }, backend, null, new Clock().Timing(draftMs: 5));
        await quiz.StartAsync();
        quiz.Choose("q_capital", "Lyon");
        await Until(() => log.Contains("draft"));
        await quiz.AdvanceAsync();
        quiz.SetAnswer("q_ocean", "Atlantic");
        await quiz.AdvanceAsync();

        Assert.Equal("start", log[0]);
        Assert.Equal("submit", log[^1]);
        Assert.Equal("""{"q_capital":"Lyon","q_ocean":"Atlantic"}""", new BdJson.Obj(sent!).ToJsonString());
        Assert.Equal(["q_capital", "q_ocean"], asked!);
        Assert.Empty(quiz.Screen.Actions); // not a local run: no retake
    }

    [Theory]
    [InlineData(true, "That answer is already locked.")]
    [InlineData(false, "Couldn't lock answer.")]
    public async Task BdErrorsShowBdsWordsAndOthersTheQuizs(bool fromBd, string shown)
    {
        using var quiz = new BdQuizController(
            new BdQuizOptions { Fields = [Capital], FeedbackMode = BdQuizFeedbackMode.Immediate, Local = false },
            new BdQuizBackend
            {
                LockAnswer = (_, _, _) => Task.FromException<BdQuizQuestionResult>(
                    fromBd ? new BdFormsException(409, "That answer is already locked.") : new IOException("offline")),
                Submit = (_, _, _) => Task.FromResult(Half),
            });
        quiz.Choose("q_capital", "Paris");
        await quiz.AdvanceAsync();
        Assert.Equal(shown, quiz.Screen.Error);
        Assert.Null(quiz.State.Pending);
    }

    [Fact]
    public async Task PracticeRunIsTimedHereAndCanBeRetaken()
    {
        var clock = new Clock();
        IReadOnlyList<string> asked = [];
        using var quiz = new BdQuizController(
            new BdQuizOptions { Fields = [Capital, Ocean], ShowTimer = true, ShuffleQuestions = true, Local = true, CanRestart = true },
            new BdQuizBackend
            {
                Submit = (_, ids, _) =>
                {
                    asked = ids;
                    return Task.FromResult(Half);
                },
            },
            null,
            clock.Timing());
        await quiz.StartAsync();
        foreach (var question in quiz.Config.Questions)
        {
            quiz.SetAnswer(question.Id, question.Id == "q_capital" ? "Paris" : "Pacific");
            clock.Advance(40);
            await quiz.AdvanceAsync();
        }

        Assert.Equal(["q_capital", "q_ocean"], asked.Order());
        Assert.Equal(80, quiz.State.Completion?.DurationSeconds);
        Assert.False(quiz.State.Completion?.TimedOut);

        quiz.Restart();
        Assert.Null(quiz.State.Completion);
        Assert.Empty(quiz.State.Answers);
        Assert.Equal(BdQuizPhase.Ready, quiz.Screen.Phase);
    }

    [Fact]
    public async Task ARetakeDropsAReplyToTheRunBefore()
    {
        var reply = new TaskCompletionSource<BdQuizCompletion>();
        using var quiz = new BdQuizController(
            new BdQuizOptions { Fields = [Ocean], Local = true },
            new BdQuizBackend { Submit = (_, _, _) => reply.Task });
        var submitting = quiz.AdvanceAsync();
        quiz.Restart();
        reply.SetResult(Half);
        await submitting;
        Assert.Null(quiz.State.Completion);
    }

    [Fact]
    public async Task AQuizNobodyIsLookingAtStopsTickingUnlessItCountsDown()
    {
        var ticks = 0;
        using var open = new BdQuizController(
            new BdQuizOptions { Fields = [Ocean], ShowTimer = true }, null, null, new Clock().Timing(tickMs: 5));
        await open.StartAsync();
        open.Resting = true;
        open.Changed += (_, _) => ticks++;
        await Task.Delay(60);
        Assert.Equal(0, ticks);
        open.Resting = false;
        await Until(() => ticks > 2);

        var clock = new Clock();
        using var timed = new BdQuizController(
            new BdQuizOptions { Fields = [Ocean], TimeLimitMinutes = 1 }, null, null, clock.Timing(tickMs: 5));
        await timed.StartAsync();
        timed.Resting = true;
        clock.Advance(61);
        await Until(() => timed.State.Completion is not null);
    }

    [Fact]
    public async Task DontKnowOnlyOnOptionalMultipleChoice()
    {
        var primes = BdFormField.FromJson("""
            {"id":"q_primes","type":"checkbox","label":"Primes?","options":["4","7"],
             "quizOptionIds":["o4","o7"],"quizAnswerKey":{"answer":{"option_id":"o7"}}}
            """);
        using var quiz = new BdQuizController(new BdQuizOptions
        {
            Fields = [Capital, primes], FeedbackMode = BdQuizFeedbackMode.Immediate, AllowDontKnow = true,
        });
        Assert.Null(quiz.Screen.Questions[0].DontKnow); // required
        quiz.Choose("q_capital", "Nice");
        await quiz.AdvanceAsync();
        await quiz.AdvanceAsync();
        Assert.Equal("I don't know", quiz.Screen.Questions[0].DontKnow?.Label);
        quiz.ChooseDontKnow("q_primes");
        Assert.Empty(quiz.State.Answers["q_primes"].ArrayValue!);
        await quiz.AdvanceAsync();
        Assert.Equal(BdQuizTone.Unsure, quiz.Screen.Feedback?.Badge.Tone);
        Assert.Equal("I don't know", quiz.Screen.Feedback?.Answer);
    }

    [Fact]
    public void ChoicesKeepTheirOrderUnlessAsked()
    {
        Assert.Equal(["Paris", "Lyon", "Nice"], new BdQuizConfig(new BdQuizOptions { Fields = [Capital] }, "s").Questions[0].Options!);
        var kept = BdFormField.FromJson("""
            {"id":"q_kept","type":"radio","label":"Kept","options":["A","B","C","D","E"],"quizKeepChoiceOrder":true,
             "quizOptionIds":["a","b","c","d","e"],"quizAnswerKey":{"answer":{"option_id":"a"}}}
            """);
        var shuffled = new BdQuizConfig(new BdQuizOptions { Fields = [kept], ShuffleChoices = true }, "s");
        Assert.Equal(["A", "B", "C", "D", "E"], shuffled.Questions[0].Options!);
    }
}

/// <summary>What <see cref="BdQuizzes"/> puts on the wire, and how it reads the answers.</summary>
public class QuizClientTests
{
    [Fact]
    public async Task LocksAnInvitedAnswerAsTheSignedInCustomer()
    {
        var stub = new Stub("""{"result":{"fieldId":"q","label":"Q","status":"correct","pointsPossible":1,"pointsEarned":1}}""");
        // A token is one path segment, slashes and all (encodeURIComponent).
        var locked = await new BdQuizzes(stub.Client, "sess_1").InvitationBackend("tok/1").LockAnswer!("q", "Paris", default);
        Assert.Equal(BdQuizQuestionStatus.Correct, locked.Status);
        Assert.Equal(HttpMethod.Post, stub.Request.Method);
        Assert.Equal("quizzes/invitations/tok%2F1/lock", stub.Request.Path);
        Assert.Equal("sess_1", stub.Request.Header("X-BD-Session-Token"));
        Assert.Equal("""{"fieldId":"q","answer":"Paris"}""", stub.Request.Body);
    }

    [Fact]
    public async Task ScoresAPracticeRun()
    {
        var stub = new Stub("""{"status":"scored","results":[],"pointsEarned":0,"pointsPossible":0,"scorePercent":0,"provisionalScorePercent":0,"passed":false}""");
        var completion = await new BdQuizzes(stub.Client).PracticeBackend("capitals")
            .Submit(new Dictionary<string, BdJson> { ["q"] = "x" }, ["q"], default);
        Assert.False(completion.Passed);
        Assert.Equal("quizzes/capitals/score", stub.Request.Path);
        Assert.Equal("""{"answers":{"q":"x"},"questionFieldIds":["q"]}""", stub.Request.Body);
        Assert.Null(stub.Request.Header("X-BD-Session-Token"));
    }

    [Fact]
    public async Task AMissingInvitationSaysWhatBdSaid()
    {
        var stub = new Stub("""{"error":"not_found","message":"This quiz invitation isn't valid."}""", HttpStatusCode.NotFound);
        var error = await Assert.ThrowsAsync<BdFormsException>(() => new BdQuizzes(stub.Client).InvitationAsync("missing"));
        Assert.Equal(404, error.Status);
        Assert.Equal("This quiz invitation isn't valid.", error.Message);
    }

    [Fact]
    public async Task ReadsAnInvitationIntoQuizOptions()
    {
        var stub = new Stub("""
            {"id":"inv_1","quizId":"qz","name":"Capitals","description":"","passingScore":70,
             "feedbackMode":"immediate","showScore":true,"resultsRequireAccount":true,"resultsUnlocked":false,
             "requireAuthentication":false,"authenticationStatus":"not_required","recipientEmailHint":"",
             "showTimer":false,"timeLimitMinutes":5,"startedAt":null,"deadlineAt":null,"serverNow":1767225600000,
             "timedOut":false,"questionFieldIds":["q_capital"],"status":"opened","expired":false,"active":true,
             "settings":{"quiz":{"shuffleChoices":true,"allowDontKnow":true}},
             "fields":[{"id":"q_capital","type":"radio","label":"Capital?","options":["Paris","Lyon"]}],
             "lockedAnswers":{"q_capital":"Paris"},
             "lockedResults":[{"fieldId":"q_capital","label":"Capital?","status":"correct","pointsPossible":1,"pointsEarned":1}],
             "attempt":null}
            """);
        var invitation = await new BdQuizzes(stub.Client).InvitationAsync("tok");
        var options = invitation.Options();
        Assert.Equal("inv_1", options.Seed);
        Assert.Equal(BdQuizFeedbackMode.Immediate, options.FeedbackMode);
        Assert.True(options.ResultsLocked);
        Assert.True(options.ShuffleChoices);
        Assert.False(options.ShuffleQuestions);
        Assert.Equal(5, options.TimeLimitMinutes);
        var initial = invitation.Initial();
        Assert.Equal("Paris", initial.Answers!["q_capital"].StringValue);
        Assert.Equal(BdQuizQuestionStatus.Correct, Assert.Single(initial.Results!).Status);
        Assert.Null(initial.Completion);
        Assert.Null(BdQuizPage.Invitation(invitation).Gate);
    }
}
