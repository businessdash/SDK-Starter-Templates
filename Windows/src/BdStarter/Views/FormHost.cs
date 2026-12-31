using System.Runtime.CompilerServices;
using System.Windows.Controls;
using BusinessDash.Forms;
using BusinessDash.Wpf;

namespace BdStarter.Views;

/// <summary>The SDK's form or quiz for the Form and Quiz sections: yours when its slug is set
/// in bd.env, else the sample. Signed in, a form is filled in as the customer.</summary>
public sealed class FormHost : ContentControl
{
    // Another section takes this off the window. What was filled in stays with its screen.
    private static readonly ConditionalWeakTable<Screen, Kept> Controls = [];

    private sealed record Kept(string? Token, ContentControl Control);

    public FormHost()
    {
        Focusable = false;
        DataContextChanged += (_, _) => Arrange();
        Loaded += (_, _) => Arrange();
        // A control has one parent at a time.
        Unloaded += (_, _) => Content = null;
    }

    private void Arrange()
    {
        if (!IsLoaded || DataContext is not Screen { App: { } app } screen) return;
        var token = app.Account.Token;
        // Someone else signed in: theirs starts empty.
        if (!Controls.TryGetValue(screen, out var kept) || kept.Token != token)
        {
            if (Make(screen, app, token) is not { } made) return;
            kept = new Kept(token, made);
            Controls.AddOrUpdate(screen, kept);
        }

        Content = kept.Control;
    }

    // The page around it scrolls.
    private static ContentControl? Make(Screen screen, AppState app, string? token) => screen switch
    {
        FormScreen { IsSample: true } => new BdForm { Scrolls = false, Schema = Sample("bd-demo-form.json") },
        FormScreen => new BdForm { Scrolls = false, Client = app.Client, Slug = app.Settings.Form, SessionToken = token },
        QuizScreen { IsSample: true } => new BdQuiz { Scrolls = false, Schema = Sample("bd-demo-quiz.json") },
        QuizScreen => new BdQuiz { Scrolls = false, Client = app.Client, Slug = app.Settings.Quiz },
        _ => null,
    };

    private static BdFormSchema Sample(string file) => BdFormSchema.FromJson(App.Embedded(file)!);
}
