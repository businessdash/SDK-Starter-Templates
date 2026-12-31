namespace BusinessDash.Forms;

/// <summary>What a quiz's page reads from a practice quiz or an invitation.</summary>
public interface IBdQuizPageInfo
{
    string Name { get; }
    string Description { get; }
    double? EstimatedMinutes { get; }
    double? TimeLimitMinutes { get; }
}

/// <summary>What an invitation's page reads, beyond the basics.</summary>
public interface IBdQuizInvitationPageInfo : IBdQuizPageInfo
{
    string? RecipientName { get; }
    bool RequireAuthentication { get; }

    /// <summary><c>not_required</c>, <c>required</c>, <c>verified</c> or <c>mismatch</c>.</summary>
    string AuthenticationStatus { get; }
    string RecipientEmailHint { get; }

    /// <summary><c>pending</c>, <c>opened</c> or <c>completed</c>.</summary>
    string Status { get; }
    bool Expired { get; }
    bool Active { get; }
}

public enum BdQuizGateKind
{
    Invalid,
    Expired,
    Closed,
    SignIn,
    SwitchAccount,
}

/// <summary>
/// The page around a quiz: a header (name, description, facts) and, when the
/// quiz can't be taken here and now, a gate in its place. The TypeScript
/// forms-core's <c>quizInvitationPage</c> and <c>quizPracticePage</c>, so an
/// app words these exactly as BD's hosted <c>/quiz-invite</c> page does.
/// </summary>
/// <param name="Gate">Shown in place of the quiz. Null: show the quiz under the header.</param>
public sealed record BdQuizPage(BdQuizPage.PageHeader? Header, BdQuizPage.PageGate? Gate = null)
{
    public sealed record PageHeader(string Eyebrow, string Title, string? Description, IReadOnlyList<string> Facts);

    public sealed record PageGate(BdQuizGateKind Kind, string? Title, string Body, GateAction? Action = null);

    /// <param name="Id"><see cref="BdQuizGateKind.SignIn"/> or <see cref="BdQuizGateKind.SwitchAccount"/>.</param>
    public sealed record GateAction(BdQuizGateKind Id, string Label, string? Href = null);

    private static IEnumerable<string> Minutes(BdQuizWords w, IBdQuizPageInfo page)
    {
        if (page.EstimatedMinutes is { } about and not 0) yield return BdQuizWords.Fill(w.AboutMinutes, ("minutes", BdJS.String(about)));
        if (page.TimeLimitMinutes is { } limit and not 0) yield return BdQuizWords.Fill(w.MinuteLimit, ("minutes", BdJS.String(limit)));
    }

    private static string? NotEmpty(string text) => text.Length > 0 ? text : null;

    /// <summary>
    /// An invitation's page. Null is an invitation that doesn't exist (or isn't
    /// this business's). The hrefs are where the sign-in and switch-account
    /// buttons go; an app can leave them null and handle the action itself.
    /// </summary>
    public static BdQuizPage Invitation(
        IBdQuizInvitationPageInfo? invitation, BdQuizWords? words = null, string? signInHref = null, string? switchAccountHref = null)
    {
        var w = words ?? new BdQuizWords();
        if (invitation is null) return new BdQuizPage(null, new PageGate(BdQuizGateKind.Invalid, null, w.Invalid));
        if (invitation.Expired) return new BdQuizPage(null, new PageGate(BdQuizGateKind.Expired, null, w.Expired));
        if (!invitation.Active && invitation.Status != "completed")
        {
            return new BdQuizPage(null, new PageGate(BdQuizGateKind.Closed, null, w.Closed));
        }

        var facts = new List<string>();
        if (!string.IsNullOrEmpty(invitation.RecipientName)) facts.Add(BdQuizWords.Fill(w.ForRecipient, ("name", invitation.RecipientName)));
        facts.AddRange(Minutes(w, invitation));
        facts.Add(invitation.RequireAuthentication ? w.AuthenticatedResponse : w.OneResponse);
        var header = new PageHeader(w.Eyebrow, invitation.Name, NotEmpty(invitation.Description), facts);
        var body = BdQuizWords.Fill(w.AccountBody, ("email", invitation.RecipientEmailHint));
        return new BdQuizPage(header, invitation.AuthenticationStatus switch
        {
            "required" => new PageGate(
                BdQuizGateKind.SignIn, w.SignInTitle, body, new GateAction(BdQuizGateKind.SignIn, w.SignInAction, signInHref)),
            "mismatch" => new PageGate(
                BdQuizGateKind.SwitchAccount, w.SwitchAccountTitle, body,
                new GateAction(BdQuizGateKind.SwitchAccount, w.SwitchAccountAction, switchAccountHref)),
            _ => null,
        });
    }

    /// <summary>A practice quiz's page.</summary>
    public static BdQuizPage Practice(IBdQuizPageInfo practice, BdQuizWords? words = null)
    {
        var w = words ?? new BdQuizWords();
        return new BdQuizPage(new PageHeader(
            w.PracticeEyebrow, practice.Name, NotEmpty(practice.Description), [.. Minutes(w, practice), w.PracticeNote]));
    }
}
