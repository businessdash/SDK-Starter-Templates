namespace BdStarter;

/// <summary>A BusinessDash form drawn with Windows controls. With <c>BD_FORM</c> set it's
/// that form; without, the sample that ships with the app.</summary>
public sealed class FormScreen(AppState app) : Screen(app)
{
    public override string Title => "Form";
    public bool IsSample => App.Client is null || App.Settings.Form.Length == 0;
    
    /// <summary>For whoever is building the app, not for a customer.</summary>
    public string? SampleNote => IsSample && App.Development
        ? "This is a sample. Set BD_FORM in bd.env to show one of your forms."
        : null;
}

/// <summary>A BusinessDash quiz. With <c>BD_QUIZ</c> set it's that practice quiz, graded by
/// BusinessDash; without, the sample, graded here.</summary>
public sealed class QuizScreen(AppState app) : Screen(app)
{
    public override string Title => "Quiz";
    public bool IsSample => App.Client is null || App.Settings.Quiz.Length == 0;

    /// <summary>For whoever is building the app, not for a customer.</summary>
    public string? SampleNote => IsSample && App.Development
        ? "This is a sample. Set BD_QUIZ in bd.env to run one of your practice quizzes."
        : null;
}
