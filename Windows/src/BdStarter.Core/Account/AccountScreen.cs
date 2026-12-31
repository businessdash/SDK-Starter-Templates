using System.ComponentModel;
using System.Text.Json;
using BusinessDash;
using BusinessDash.SignIn;

namespace BdStarter;

/// <summary>One of the customer's jobs, with a way to review it.</summary>
public sealed class JobCard(AppState app, CustomerJob job)
{
    public CustomerJob Job { get; } = job;
    public ReviewWriter Writer { get; } = new(app, jobId: job.Id);
}

/// <summary>
/// The account: signed out, the sign-in screen; signed in, the customer's plan, their
/// current and past jobs with a review for each, their todos, signing out, and deleting
/// their account. The rules and the words are <see cref="AccountText"/>'s, the same as
/// every BusinessDash starter's.
/// </summary>
public sealed class AccountScreen : Screen
{
    private string? _loadedFor;
    private JsonElement? _subscription;
    private PlanChange? _planChange;
    private bool _workFailed;
    private CustomerWork? _work;

    public AccountScreen(AppState app) : base(app)
    {
        SignOutCommand = new Command(SignOutAsync);
        PlanCommand = new Command(ChangePlanAsync);
        RetryCommand = new Command(LoadAsync);
        TodosCommand = new Command(() => App.Open(new TodosScreen(App)));
        AskToDeleteCommand = new Command(() => Ask(deleting: true));
        KeepCommand = new Command(() => Ask(deleting: false));
        DeleteCommand = new Command(() =>
        {
            Ask(deleting: false);
            return App.Account.DeleteAccountAsync();
        });
        // [bd:devicestore]
        DiscardCommand = new Command(() =>
        {
            ConfirmingSignOut = false;
            App.Account.SignOut();
        });
        StayCommand = new Command(() =>
        {
            ConfirmingSignOut = false;
            Changed();
        });
        // [/bd:devicestore]
        app.Account.PropertyChanged += AccountChanged;
    }

    public override string Title => "Account";
    public Command SignOutCommand { get; }
    public Command PlanCommand { get; }
    public Command RetryCommand { get; }
    public Command TodosCommand { get; }
    public Command AskToDeleteCommand { get; }
    public Command KeepCommand { get; }
    public Command DeleteCommand { get; }

    private AccountViewModel Account => App.Account;
    public string? Notice => App.Client is null ? Words.NotConnected : null;
    public bool Checking => App.Client is not null && Account.Checking;
    public bool ShowsSignIn => App.Client is not null && !Account.Checking && !Account.SignedIn;
    public bool ShowsAccount => Account.SignedIn;

    public string Greeting => AccountText.Greeting(Account.FirstName);
    public string SignedInAs => $"Signed in as {Account.Name}";

    // Plan

    /// <summary>Null without a plan, and when the plan can't be read.</summary>
    public PlanSummary? Plan => PlanSummary.From(_subscription, _planChange);

    /// <summary>False while it loads, and with no plan and none on sale.</summary>
    public bool ShowsPlan => PlanSummary.IsShown(_subscription, PlanProblem);
    public bool HasPlan => Plan is not null;
    public bool CanChangePlan => Plan is { CanChange: true };
    public string? NoPlan => Plan is null ? AccountText.NoPlan : null;
    public bool ChangingPlan { get; private set; }
    public bool PlanIdle => !ChangingPlan;
    public string? PlanProblem { get; private set; }

    // Jobs

    public IReadOnlyList<JobCard> CurrentJobs { get; private set; } = [];
    public IReadOnlyList<JobCard> PastJobs { get; private set; } = [];
    public bool HasCurrentJobs => CurrentJobs.Count > 0;
    public bool HasPastJobs => PastJobs.Count > 0;
    public bool LoadingJobs => ShowsAccount && _work is null && !_workFailed;

    /// <summary>Why there are no jobs to show.</summary>
    public string? JobsNote => _workFailed
        ? AccountText.JobsFailed
        : _work switch
        {
            { Unlinked: true } => AccountText.Unlinked,
            { Jobs.Count: 0 } => AccountText.NoJobs,
            _ => null,
        };
    public bool CanRetryJobs => _workFailed;

    // Deleting

    public bool ConfirmingDelete { get; private set; }
    public bool Deleting => Account.Deleting;
    public bool CanDelete => !Deleting;
    public string? DeleteProblem => Account.DeleteProblem;

    public override Task ShowAsync() => LoadAsync();

    private async Task LoadAsync()
    {
        if (App.Client is not { } client || Account.Token is not { } token) return;
        if (_loadedFor == token && !_workFailed) return;
        _loadedFor = token;
        _workFailed = false;
        Changed();
        var portal = client.Portal(token);
        var plan = Try(async () =>
        {
            var reply = await portal.SubscriptionAsync(Closed);
            if (Account.Token != token) return;
            _subscription = reply;
            Changed();
        });
        CustomerWork? work = null;
        var error = await Try(async () => work = CustomerWork.From(await portal.WorkAsync(Closed)));
        // They signed out, or in as someone else, meanwhile.
        if (Account.Token != token) return;
        _work = work;
        _workFailed = error is not null;
        if (work is { Unlinked: false })
        {
            CurrentJobs = work.CurrentJobs.Select(job => new JobCard(App, job)).ToList();
            PastJobs = work.PastJobs.Select(job => new JobCard(App, job)).ToList();
        }

        Changed();
        await plan;
    }

    /// <summary>Cancels at the end of the paid period, or takes a pending cancel back.</summary>
    public async Task ChangePlanAsync()
    {
        if (App.Client is not { } client || Account.Token is not { } token) return;
        if (Plan is not { CanChange: true } plan || ChangingPlan) return;
        ChangingPlan = true;
        PlanProblem = null;
        Changed();
        var portal = client.Portal(token);
        var error = await Try(() =>
            plan.CancelPending ? portal.ResumeSubscriptionAsync(Closed) : portal.CancelSubscriptionAsync(Closed));
        if (Account.Token == token)
        {
            if (error is null) _planChange = plan.CancelPending ? PlanChange.Resumed : PlanChange.Cancelled;
            else PlanProblem = AccountText.PlanFailed;
        }

        ChangingPlan = false;
        Changed();
    }

    public async Task SignOutAsync()
    {
        // [bd:devicestore]
        // Todos added offline and not sent yet: signing out would drop them, so ask first.
        if (Account.UserId is { } owner && App.DeviceStore is { } store
            && await Task.Run(() => store.UnsentCount(owner)) > 0)
        {
            ConfirmingSignOut = true;
            Changed();
            return;
        }

        // [/bd:devicestore]
        Account.SignOut();
        await Task.CompletedTask;
    }
    // [bd:devicestore]

    public bool ConfirmingSignOut { get; private set; }
    public Command DiscardCommand { get; }
    public Command StayCommand { get; }
    // [/bd:devicestore]

    private void Ask(bool deleting)
    {
        ConfirmingDelete = deleting;
        Changed();
    }

    /// <summary>Someone else, or nobody: nothing of the last customer's stays on screen.</summary>
    private void AccountChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_loadedFor is not null && _loadedFor != Account.Token)
        {
            _loadedFor = null;
            _subscription = null;
            _planChange = null;
            _work = null;
            _workFailed = false;
            PlanProblem = null;
            ConfirmingDelete = false;
            CurrentJobs = PastJobs = [];
        }

        Changed();
        if (Account.SignedIn && _loadedFor is null && App.Current == this) _ = LoadQuietlyAsync();
    }

    private async Task LoadQuietlyAsync()
    {
        try
        {
            await LoadAsync();
        }
        catch (OperationCanceledException)
        {
            // The app closed first.
        }
    }
}
