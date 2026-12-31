using BusinessDash.Forms;

namespace BdStarter.Tests;

public class SampleTests
{
    private static string Read(string file, [System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        File.ReadAllText(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "BdStarter", "Assets", file));

    [Theory]
    [InlineData("errors", 0, false)]
    [InlineData("call", 0, false)]
    [InlineData("step-2", 1, false)]
    [InlineData("step-3", 2, false)]
    [InlineData("sent", 2, true)]
    public async Task TheSampleFormGetsToEachStep(string state, int step, bool sent)
    {
        var schema = BdFormSchema.FromJson(Read("bd-demo-form.json"));
        var form = new BdFormController(schema, new BdLocalFormsBackend(schema));
        await form.LoadAsync();
        await Samples.Form[state](form);
        Assert.Equal((3, step, sent), (form.StepCount, form.CurrentStep, form.IsSubmitted));
        Assert.Equal(state == "errors", form.State.Errors.Count > 0);
        // 40 hours at $125.
        if (step > 1) Assert.Equal(5000, form.Value("estimate")?.DoubleValue);
    }

    [Theory]
    [InlineData("question", BdQuizPhase.Question, 0)]
    [InlineData("feedback-right", BdQuizPhase.Feedback, 0)]
    [InlineData("feedback-wrong", BdQuizPhase.Feedback, 0)]
    [InlineData("text", BdQuizPhase.Question, 2)]
    [InlineData("results", BdQuizPhase.Done, 3)]
    public async Task TheSampleQuizGetsToEachScreen(string state, BdQuizPhase phase, int index)
    {
        var fields = BdFormSchema.FromJson(Read("bd-demo-quiz.json")).Fields;
        // As BdQuiz takes a bundled quiz.
        using var quiz = new BdQuizController(new BdQuizOptions { Fields = fields, FeedbackMode = BdQuizFeedbackMode.Immediate, AllowDontKnow = true });
        await Samples.Quiz[state](quiz);
        Assert.Equal((phase, index), (quiz.Screen.Phase, quiz.State.Index));
        if (state == "feedback-right") Assert.Equal(BdQuizTone.Correct, quiz.Screen.Feedback?.Badge.Tone);
        if (state == "feedback-wrong") Assert.Equal(BdQuizTone.Incorrect, quiz.Screen.Feedback?.Badge.Tone);
        if (phase == BdQuizPhase.Done) Assert.Equal(4, Assert.IsType<BdQuizDone.Results>(quiz.Screen.Done).Items.Count);
    }
}
