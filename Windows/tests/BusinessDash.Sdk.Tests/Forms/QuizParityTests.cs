using System.Text.Json;
using BusinessDash.Forms;
using static BusinessDash.Sdk.Tests.Forms.Parity;

namespace BusinessDash.Sdk.Tests.Forms;

/// <summary>
/// Replays <c>quiz-parity.json</c>: quizzes run through the TypeScript
/// forms-core by <c>sdk/scripts/quiz-parity.ts</c>, with every screen and state
/// TS produced. The native quiz must show a taker exactly what the web quiz shows.
/// </summary>
public class QuizParityTests
{
    private static readonly BdJson Fixtures = Load("quiz-parity.json");

    /// <summary>The path of the first difference, or null. A missing key equals null (TypeScript writes null where we leave it out).</summary>
    private static string? Diff(BdJson? a, BdJson? b, string path = "$")
    {
        if (a is BdJson.Arr x && b is BdJson.Arr y && x.Items.Count == y.Items.Count)
        {
            return x.Items.Select((item, i) => Diff(item, y.Items[i], $"{path}[{i}]")).FirstOrDefault(d => d is not null);
        }

        if (a is BdJson.Obj m && b is BdJson.Obj n)
        {
            return m.Fields.Keys.Union(n.Fields.Keys).Order(StringComparer.Ordinal)
                .Select(key => Diff(a[key], b[key], $"{path}.{key}")).FirstOrDefault(d => d is not null);
        }

        return Same(a, b, 1e-9) ? null : $"{path}: {Show(a)} ≠ {Show(b)}";
    }

    [Fact]
    public void DiffCatchesDifferences()
    {
        static BdJson J(string text) => BdJson.Parse(text);
        Assert.NotNull(Diff(J("""{"a":1}"""), J("""{"a":2}""")));
        Assert.NotNull(Diff(J("""{"a":1}"""), J("{}")));
        Assert.NotNull(Diff(J("""{"a":"x"}"""), J("""{"a":"y"}""")));
        Assert.NotNull(Diff(J("[1,2]"), J("[1]")));
        Assert.NotNull(Diff(J("""{"a":{"b":true}}"""), J("""{"a":{"b":false}}""")));
        Assert.Null(Diff(J("""{"a":null}"""), J("{}")));
    }

    [Fact]
    public void WordsMatch()
    {
        var ours = typeof(BdQuizWords).GetProperties()
            .Where(property => property.PropertyType == typeof(string))
            .ToDictionary(p => JsonNamingPolicy.CamelCase.ConvertName(p.Name), p => (string?)p.GetValue(new BdQuizWords()));
        Assert.Equal(Fixtures["words"]!.ObjectValue!.ToDictionary(pair => pair.Key, pair => pair.Value.StringValue), ours);
    }

    [Fact]
    public void SeedHash()
    {
        var misses = new Misses();
        foreach (var c in Cases(Fixtures, "seedHash"))
        {
            var got = BdQuizArrange.SeedHash(c["text"]!.StringValue!);
            misses.Expect(got == c["hash"]!.DoubleValue, () => $"hash({c["text"]}) = {got}, TS {c["hash"]}");
        }

        misses.Check();
    }

    [Fact]
    public void SeededOrder()
    {
        var misses = new Misses();
        foreach (var c in Cases(Fixtures, "seededOrder"))
        {
            var got = BdQuizArrange.SeededOrder((int)c["count"]!.DoubleValue!, c["seed"]!.StringValue!);
            misses.Expect(got.SequenceEqual(c["order"]!.ArrayValue!.Select(n => (int)n.DoubleValue!)), () => $"order({c["count"]}, {c["seed"]}) = {string.Join(',', got)}, TS {c["order"]}");
        }

        misses.Check();
    }

    [Fact]
    public void Durations()
    {
        var misses = new Misses();
        foreach (var c in Cases(Fixtures, "durations"))
        {
            var got = BdQuizEngine.DurationLabel(c["seconds"]!.DoubleValue!.Value);
            misses.Expect(got == c["label"]!.StringValue, () => $"duration({c["seconds"]}) = {got}, TS {c["label"]}");
        }

        misses.Check();
    }

    [Fact]
    public void AnswerText()
    {
        var misses = new Misses();
        foreach (var c in Cases(Fixtures, "answerText"))
        {
            var got = BdQuizEngine.AnswerText(c["value"]);
            misses.Expect(got == c["text"]!.StringValue, () => $"answerText({Show(c["value"])}) = {got}, TS {c["text"]}");
        }

        misses.Check();
    }

    [Fact]
    public void Scoring()
    {
        var misses = new Misses();
        foreach (var c in Cases(Fixtures, "scoring"))
        {
            var fields = c["fields"]!.ArrayValue!.Select(BdFormField.FromJson).ToList();
            var score = BdQuizScoring.Score(fields, c["answers"]?.ObjectValue ?? new Dictionary<string, BdJson>(), c["passingScore"]!.DoubleValue!.Value);
            var diff = Diff(FormsJson.Write(score), c["score"]);
            misses.Expect(diff is null, () => $"scoring {c["name"]}: {diff}");
        }

        misses.Check();
    }

    private sealed class Page(BdJson json) : IBdQuizInvitationPageInfo
    {
        private string Text(string key, string fallback = "") => json[key]?.StringValue ?? fallback;

        public string Name => Text("name");
        public string Description => Text("description");
        public double? EstimatedMinutes => json["estimatedMinutes"]?.DoubleValue;
        public double? TimeLimitMinutes => json["timeLimitMinutes"]?.DoubleValue;
        public string? RecipientName => json["recipientName"]?.StringValue;
        public bool RequireAuthentication => json["requireAuthentication"] == BdJson.True;
        public string AuthenticationStatus => Text("authenticationStatus", "not_required");
        public string RecipientEmailHint => Text("recipientEmailHint");
        public string Status => Text("status", "pending");
        public bool Expired => json["expired"] == BdJson.True;
        public bool Active => json["active"] != BdJson.False;
    }

    [Fact]
    public void Pages()
    {
        var misses = new Misses();
        foreach (var c in Cases(Fixtures, "pages"))
        {
            var page = c["practice"] is { } practice
                ? BdQuizPage.Practice(new Page(practice))
                : BdQuizPage.Invitation(
                    c["invitation"] is { IsNull: false } invitation ? new Page(invitation) : null,
                    signInHref: c["links"]?["signInHref"]?.StringValue,
                    switchAccountHref: c["links"]?["switchAccountHref"]?.StringValue);
            var diff = Diff(FormsJson.Write(page), c["page"]);
            misses.Expect(diff is null, () => $"page {c["name"]}: {diff}");
        }

        misses.Check();
    }

    [Fact]
    public void Runs()
    {
        var misses = new Misses();
        foreach (var run in Cases(Fixtures, "runs"))
        {
            var config = new BdQuizConfig(BdQuizOptions.FromJson(run["options"]!), run["seed"]!.StringValue!);
            var initial = run["initial"] is { } left ? FormsJson.Read<BdQuizInitial>(left) : null;
            var at = run["start"]!.DoubleValue!.Value;
            var state = BdQuizEngine.InitialState(config, initial, at);
            var views = run["views"]!.ArrayValue!;
            var states = run["states"]!.ArrayValue!;
            var events = run["events"]!.ArrayValue!;
            Assert.Equal(events.Count + 1, views.Count);

            bool Agrees(int i)
            {
                var diff = Diff(FormsJson.Write(BdQuizScreen.Of(config, state, at)), views[i]) is { } view ? $"view {view}"
                    : Diff(FormsJson.Write(state), states[i]) is { } kept ? $"state {kept}" : null;
                misses.Expect(diff is null, () => $"run {run["name"]}, step {i}: {diff}");
                return diff is null;
            }

            if (!Agrees(0)) continue;
            foreach (var (i, step) in events.Index())
            {
                at = step["at"]!.DoubleValue!.Value;
                state = After(config, state, step, at);
                if (!Agrees(i + 1)) break;
            }
        }

        misses.Check();
    }

    private static BdQuizState After(BdQuizConfig config, BdQuizState state, BdJson step, double at)
    {
        BdQuizState Finished(BdQuizState now, IReadOnlyDictionary<string, BdJson> answers) => BdQuizEngine.Completed(now, step["completion"] is { } sent
            ? FormsJson.Read<BdQuizCompletion>(sent)
            : BdQuizEngine.LocalCompletion(config, now, answers, at));

        switch (step["do"]!.StringValue)
        {
            case "answer": return BdQuizEngine.SetAnswer(config, state, step["fieldId"]!.StringValue!, step["value"] ?? BdJson.Null);
            case "dontKnow": return BdQuizEngine.ChooseDontKnow(config, state, step["fieldId"]!.StringValue!);
            case "back": return BdQuizEngine.Back(config, state);
            case "fail": return BdQuizEngine.Failed(state, step["message"]!.StringValue!);
            case "view": return state;
            case "start":
                var info = step["info"] is { } sent ? FormsJson.Read<BdQuizStartInfo>(sent) : BdQuizEngine.LocalStart(config, at);
                return BdQuizEngine.Started(state, info, at);
            case "tick":
                return BdQuizEngine.DeadlinePassed(config, state, at) ? Finished(BdQuizEngine.TimeUp(state), state.Answers) : state;
            case "advance":
                var next = BdQuizEngine.Advance(config, state, at);
                if (next.Submit is { } answers) return Finished(next.State, answers);
                if (next.Lock is not { } locked) return next.State;
                var result = step["result"] is { } verdict
                    ? FormsJson.Read<BdQuizQuestionResult>(verdict)
                    : BdQuizEngine.LocalResult(config, locked.FieldId, locked.Answer);
                return result is null
                    ? BdQuizEngine.Failed(next.State, config.Words.Unscorable)
                    : BdQuizEngine.Locked(config, next.State, locked.FieldId, locked.Answer, result, at);
            default: throw new InvalidOperationException($"Unknown event {step["do"]}.");
        }
    }

    /// <summary>Results round-trip through the wire types unchanged (a resumed quiz reads them back).</summary>
    [Fact]
    public void ResultsRoundTrip()
    {
        var misses = new Misses();
        foreach (var c in Cases(Fixtures, "scoring"))
        {
            var results = c["score"]!["results"]!;
            var diff = Diff(FormsJson.Write(FormsJson.Read<List<BdQuizQuestionResult>>(results)), results);
            misses.Expect(diff is null, () => $"round trip {c["name"]}: {diff}");
        }

        misses.Check();
    }
}
