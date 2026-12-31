using System.Globalization;
using System.Text.Json;

namespace BusinessDash;

/// <summary>
/// The words the Account screen shows, and how a job and a plan read. The same
/// rules and words as every BusinessDash starter's account page.
/// </summary>
public static class AccountText
{
    public const string Intro = "Your jobs, quotes, and invoices live here.";
    public const string Unlinked =
        "We couldn't find any jobs linked to your account yet. Once we've started work for you, it'll show up here.";
    public const string NoJobs = "You don't have any jobs yet.";
    public const string JobsFailed = "We couldn't load your jobs just now. Please try again in a minute.";
    public const string NoPlan = "You don't have a plan yet.";
    public const string PlanFailed = "We couldn't change your plan. Please try again.";
    public const string ReviewSent = "Thanks! Your review was submitted and will appear once it's approved.";

    /// <summary>"Welcome back, Ada.", or what the screen is for when there's no name.</summary>
    public static string Greeting(string? firstName) =>
        firstName?.Trim() is { Length: > 0 } name ? $"Welcome back, {name}." : Intro;

    /// <summary>"Sep 3, 2026" (in UTC), or null without a date.</summary>
    public static string? Date(string? iso) =>
        PostHtml.FormatDate(iso, brief: true) is { Length: > 0 } date ? date : null;

    /// <summary>"in_progress" reads "In Progress".</summary>
    public static string Status(string? status) =>
        string.Join(' ', (status ?? "")
            .Split(['_', '-', ' '], StringSplitOptions.RemoveEmptyEntries)
            .Select(word => char.ToUpper(word[0], CultureInfo.InvariantCulture) + word[1..]));
}

/// <summary>One of the customer's jobs.</summary>
public sealed record CustomerJob(
    string Id,
    string? Name = null,
    string? Status = null,
    string? StartDate = null,
    string? DueDate = null,
    string? StatusCompletedAt = null)
{
    /// <summary>Done jobs have the day they were completed.</summary>
    public bool IsPast => !string.IsNullOrEmpty(StatusCompletedAt);

    public string Title => Name?.Trim() is { Length: > 0 } name ? name : "Service job";

    public string Badge => IsPast ? "Completed" : "In progress";

    /// <summary>"Scheduled · Started Sep 3, 2026 · Due Sep 10, 2026".</summary>
    public string Details
    {
        get
        {
            var done = AccountText.Date(StatusCompletedAt);
            var started = AccountText.Date(StartDate);
            var due = IsPast ? null : AccountText.Date(DueDate);
            var parts = new[]
            {
                AccountText.Status(Status),
                done is not null ? $"Completed {done}" : started is not null ? $"Started {started}" : null,
                due is not null ? $"Due {due}" : null,
            };
            return string.Join(" · ", parts.Where(part => !string.IsNullOrEmpty(part)));
        }
    }
}

/// <summary>The jobs in the portal's work feed (<see cref="PortalResource.WorkAsync"/>).</summary>
/// <param name="Unlinked">The sign-in's email matches no customer of this business yet.</param>
public sealed record CustomerWork(bool Unlinked, IReadOnlyList<CustomerJob> Jobs)
{
    public IReadOnlyList<CustomerJob> CurrentJobs => [.. Jobs.Where(job => !job.IsPast)];

    public IReadOnlyList<CustomerJob> PastJobs => [.. Jobs.Where(job => job.IsPast)];

    public static CustomerWork From(JsonElement? work) => new(
        work.Flag("unlinked"),
        [.. work.At("jobs").Items()
            .Where(job => job.Text("id") is not null)
            .Select(job => new CustomerJob(
                job.Text("id")!,
                job.Text("name"),
                job.Text("status"),
                job.Text("startDate"),
                job.Text("dueDate"),
                job.Text("statusCompletedAt")))]);
}

/// <summary>
/// What the customer last did to their plan. It wins over the stored status,
/// which lags until the payment provider confirms.
/// </summary>
public enum PlanChange
{
    Cancelled,
    Resumed,
}

/// <summary>The customer's plan, ready to show.</summary>
/// <param name="Note">What happens next: "Renews Sep 3, 2026."</param>
/// <param name="CanChange">False for a plan bought for good: there's nothing to cancel.</param>
public sealed record PlanSummary(string Name, bool CancelPending, string Note, bool CanChange)
{
    public string Badge => CancelPending ? "Cancelled" : "Active";

    public string Action => CancelPending ? "Keep my plan" : "Cancel plan";

    /// <summary>
    /// Whether "Your plan" has something to say: a plan they hold, plans on sale,
    /// or a change that failed. An answer that couldn't be read (null) says
    /// nothing: "You don't have a plan yet." could be untrue.
    /// </summary>
    public static bool IsShown(JsonElement? reply, string? problem = null) =>
        From(reply) is not null || reply.At("offerings").Items().Any() || problem is not null;

    /// <summary>
    /// From <see cref="PortalResource.SubscriptionAsync"/>; null without a plan
    /// they have access to. <c>hasAccess</c> decides, never <c>status</c>: a
    /// cancelled plan keeps its access until the paid period ends.
    /// </summary>
    public static PlanSummary? From(JsonElement? reply, PlanChange? change = null)
    {
        var plan = reply.At("subscription");
        if (!plan.Flag("hasAccess")) return null;
        var name = plan.Text("plan", "name") ?? "Subscription";
        if (plan.Text("type") == "lifetime")
        {
            return new PlanSummary(name, CancelPending: false, "Yours for good. Nothing renews.", CanChange: false);
        }

        var pending = change is { } made ? made == PlanChange.Cancelled : plan.Flag("cancelledButActive");
        var until = AccountText.Date(plan.Text("expiresAt"));
        var note = (pending, until) switch
        {
            (true, null) => "It won't renew. You keep everything.",
            (true, _) => $"It won't renew. You keep everything until {until}.",
            (false, null) => "Renews automatically.",
            _ => $"Renews {until}.",
        };
        return new PlanSummary(name, pending, note, CanChange: true);
    }
}
