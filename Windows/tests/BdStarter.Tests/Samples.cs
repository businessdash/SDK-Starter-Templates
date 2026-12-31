using BusinessDash.Forms;

namespace BdStarter.Tests;

/// <summary>
/// The sample form and quiz, taken as far as each of their states. The tests
/// here check the way there; the screen tests take a picture of each.
/// </summary>
internal static class Samples
{
    public static readonly IReadOnlyDictionary<string, Func<BdFormController, Task>> Form = new Dictionary<string, Func<BdFormController, Task>>
    {
        ["errors"] = form =>
        {
            form.Next();
            return Task.CompletedTask;
        },
        ["call"] = form =>
        {
            form.SetValue("contact_by", "Phone call");
            return Task.CompletedTask;
        },
        ["step-2"] = form =>
        {
            ToStep2(form);
            return Task.CompletedTask;
        },
        ["step-3"] = form =>
        {
            ToStep3(form);
            return Task.CompletedTask;
        },
        ["sent"] = async form =>
        {
            ToStep3(form);
            form.SetValue(new BdFieldPath("page_name", new BdFieldPath("pages").In(0)), "Home");
            form.SetValue(new BdFieldPath("page_name", new BdFieldPath("pages").In(1)), "About us");
            form.SetValue("consent", true);
            await form.SubmitAsync();
        },
    };

    public static readonly IReadOnlyDictionary<string, Func<BdQuizController, Task>> Quiz = new Dictionary<string, Func<BdQuizController, Task>>
    {
        ["question"] = quiz => quiz.StartAsync(),
        ["feedback-right"] = quiz => AnswerAsync(quiz, () => quiz.Choose("q_capital", "Paris")),
        ["feedback-wrong"] = quiz => AnswerAsync(quiz, () => quiz.Choose("q_capital", "Nice")),
        ["text"] = async quiz =>
        {
            await AnswerAsync(quiz, () => quiz.Choose("q_capital", "Paris"));
            await quiz.AdvanceAsync();
            await AnswerAsync(quiz, () => quiz.Choose("q_primes", "9"));
            await quiz.AdvanceAsync();
        },
        ["results"] = async quiz =>
        {
            await quiz.StartAsync();
            for (var turn = 0; turn < 20 && quiz.Screen.Phase != BdQuizPhase.Done; turn++)
            {
                if (quiz.Screen.Phase == BdQuizPhase.Question)
                {
                    var question = quiz.Screen.Questions[0];
                    if (question.Choices is [var first, ..]) quiz.Choose(question.Field.Id, first.Label);
                    else quiz.SetAnswer(question.Field.Id, "Pacific");
                }

                await quiz.AdvanceAsync();
            }
        },
    };

    private static void ToStep2(BdFormController form)
    {
        form.SetValue("name", BdJson.Object(("first", "Ada"), ("last", "Lovelace-Montgomery of Ashby-de-la-Zouch")));
        form.SetValue("email", "ada@example.com");
        form.SetValue("contact_by", "Email");
        form.Next();
    }

    private static void ToStep3(BdFormController form)
    {
        ToStep2(form);
        form.SetValue("service", "New website");
        form.SetValue("hours", 40);
        form.SetValue("rate", 125);
        form.Next();
        form.SetValue("brief", "<p>Two <strong>languages</strong></p><ul><li>English</li><li>Welsh</li></ul>");
        form.AddEntry("pages");
        form.AddFiles("files", [new BdPickedFile([1, 2, 3], "a-floor-plan-with-a-very-long-file-name-indeed.pdf", "application/pdf")]);
        form.SetValue("rating", 4);
    }

    private static async Task AnswerAsync(BdQuizController quiz, Action answer)
    {
        await quiz.StartAsync();
        answer();
        await quiz.AdvanceAsync();
    }
}
