using System.Text.RegularExpressions;

namespace BusinessDash.Forms;

/// <summary>
/// Every word a quiz screen shows. Replace any to reword or localize:
/// <c>new BdQuizWords { Start = "Begin" }</c>.
/// </summary>
/// <remarks>
/// The defaults are the TypeScript forms-core's <c>QUIZ_WORDS</c>, which BD's
/// hosted quiz shows; <c>QuizParityTests</c> fails if one drifts. <c>{name}</c>
/// placeholders are filled in by <see cref="Fill"/>.
/// </remarks>
public sealed partial record BdQuizWords
{
    public string Empty { get; init; } = "This quiz has no questions yet.";
    public string ReadyTitle { get; init; } = "Ready to begin?";
    public string ReadyLimitOne { get; init; } = "You have 1 minute. The quiz submits automatically when time expires, and unanswered questions are marked incorrect.";
    public string ReadyLimitMany { get; init; } = "You have {minutes} minutes. The quiz submits automatically when time expires, and unanswered questions are marked incorrect.";
    public string ReadyElapsed { get; init; } = "The elapsed timer begins when you press Start. It does not impose a deadline.";
    public string Start { get; init; } = "Start quiz";
    public string Starting { get; init; } = "Starting…";
    public string TimeRemaining { get; init; } = "Time remaining";
    public string ElapsedTime { get; init; } = "Elapsed time";
    public string Paused { get; init; } = "Paused";
    public string QuestionOf { get; init; } = "Question {number} of {total}";
    public string AnsweredOf { get; init; } = "{answered} of {total} answered";
    public string LocksWhenChecked { get; init; } = "Answers lock when checked";
    public string EndNotice { get; init; } = "Answers and rationale appear after the complete quiz is submitted.";
    public string EndNoticeHidden { get; init; } = "Your answers are reviewed after you submit.";
    public string CheckAnswer { get; init; } = "Check answer";
    public string LockAnswer { get; init; } = "Lock answer & check";
    public string Checking { get; init; } = "Checking…";
    public string Next { get; init; } = "Next";
    public string NextQuestion { get; init; } = "Next question";
    public string Back { get; init; } = "Back";
    public string SeeResults { get; init; } = "See results";
    public string Finish { get; init; } = "Finish quiz";
    public string Submit { get; init; } = "Submit quiz";
    public string Submitting { get; init; } = "Submitting…";
    public string DontKnow { get; init; } = "I don't know";
    public string Required { get; init; } = "{label} is required.";
    public string Correct { get; init; } = "Correct";
    public string PartiallyCorrect { get; init; } = "Partially correct";
    public string Incorrect { get; init; } = "Incorrect";
    public string PendingAi { get; init; } = "AI review pending";
    public string Unscored { get; init; } = "Not scored";
    public string Accurate { get; init; } = "{percent}% accurate";
    public string YourAnswer { get; init; } = "Your answer";
    public string AcceptedAnswer { get; init; } = "Accepted answer";
    public string Why { get; init; } = "Why";
    public string WhyAccepted { get; init; } = "Why the accepted answer is correct";
    public string WhyOthers { get; init; } = "Why the other choices are wrong";
    public string NoAnswer { get; init; } = "No answer";
    public string Yes { get; init; } = "Yes";
    public string No { get; init; } = "No";
    public string ResultsEyebrow { get; init; } = "Quiz results";
    public string Provisional { get; init; } = "Provisional score · AI review is still pending";
    public string Passed { get; init; } = "Passing score achieved";
    public string NotPassed { get; init; } = "Passing score not achieved";
    public string Tally { get; init; } = "{correct} / {total} correct";
    public string TimeLimitReached { get; init; } = "Time limit reached";
    public string Completed { get; init; } = "Completed";
    public string InDuration { get; init; } = "{label} in {duration}";
    public string MessageExcellent { get; init; } = "Excellent. You know this material well.";
    public string MessageSolid { get; init; } = "Solid. Review the ones you missed.";
    public string MessageGettingThere { get; init; } = "Getting there. Review the ones you missed and try again.";
    public string MessageKeepGoing { get; init; } = "Keep going. Study the material and try again.";
    public string Retake { get; init; } = "Retake";
    public string SubmittedEyebrow { get; init; } = "Quiz submitted";
    public string SubmittedTitle { get; init; } = "Thanks — your responses are in.";
    public string SubmittedBody { get; init; } = "The team will review your answers and follow up with next steps.";
    public string LockedEyebrow { get; init; } = "Quiz complete";
    public string LockedTitle { get; init; } = "Your results are ready.";
    public string LockedBody { get; init; } = "Sign in — or create a free account with the email this invitation was sent to — to see how you did.";
    public string LockedAction { get; init; } = "Sign in to see your results";
    public string StartFailed { get; init; } = "Couldn't start quiz.";
    public string LockFailed { get; init; } = "Couldn't lock answer.";
    public string SubmitFailed { get; init; } = "Couldn't submit quiz.";
    public string DraftFailed { get; init; } = "Couldn't save quiz progress.";
    public string TimedSubmitFailed { get; init; } = "Couldn't submit the timed quiz.";
    public string Unscorable { get; init; } = "The answer could not be scored.";
    public string Loading { get; init; } = "Loading your quiz…";
    public string LoadFailed { get; init; } = "We couldn't load your quiz just now. Your progress is saved.";
    public string TryAgain { get; init; } = "Try again";
    public string Invalid { get; init; } = "This quiz invitation isn't valid or has been withdrawn.";
    public string Expired { get; init; } = "This quiz invitation has expired.";
    public string Closed { get; init; } = "This quiz is not currently accepting responses.";
    public string SignInTitle { get; init; } = "Sign in to begin";
    public string SwitchAccountTitle { get; init; } = "Different account required";
    public string AccountBody { get; init; } = "This invitation must be completed by the account matching {email}.";
    public string SignInAction { get; init; } = "Sign in to continue";
    public string SwitchAccountAction { get; init; } = "Sign out and switch account";
    public string Eyebrow { get; init; } = "Competency quiz";
    public string PracticeEyebrow { get; init; } = "Practice quiz";
    public string ForRecipient { get; init; } = "For {name}";
    public string AboutMinutes { get; init; } = "About {minutes} minutes";
    public string MinuteLimit { get; init; } = "{minutes} minute limit";
    public string AuthenticatedResponse { get; init; } = "Authenticated response";
    public string OneResponse { get; init; } = "One response per invitation";
    public string PracticeNote { get; init; } = "Practice — nothing is recorded";

    [GeneratedRegex(@"\{([a-zA-Z]+)\}")]
    private static partial Regex Placeholder();

    /// <summary><c>{name}</c> → value; unknown names stay as written.</summary>
    public static string Fill(string template, params (string Name, string Value)[] values) =>
        Placeholder().Replace(template, match => Array.Find(values, pair => pair.Name == match.Groups[1].Value).Value ?? match.Value);
}
