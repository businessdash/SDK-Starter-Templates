using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using BusinessDash.Forms;

namespace BusinessDash.Wpf;

/// <summary>
/// A BusinessDash quiz in Windows' own controls: a practice quiz by its slug,
/// or an invited one by the token in its link. Choices, typed answers, "I don't
/// know", a countdown that submits by itself, and why each answer was right or
/// wrong, as it goes or at the end.
/// </summary>
/// <example><code>
/// &lt;bd:BdQuiz Client="{Binding Client}" Slug="capitals" Submitted="OnFinished" /&gt;
/// &lt;bd:BdQuiz Client="{Binding Client}" Invitation="{Binding Token}" SessionToken="{Binding Session}" SignInRequested="OnSignIn" /&gt;
/// </code></example>
/// <remarks>It fits, scrolls and follows the theme as <see cref="BdForm"/> does.</remarks>
public class BdQuiz : ContentControl
{
    /// <summary>The sign-in button's address. It never leaves the app: <see cref="SignInRequested"/> is what it does.</summary>
    private const string SignInHere = "bd-quiz:sign-in";

    public static readonly DependencyProperty ClientProperty = Source<BdClient>(nameof(Client));
    public static readonly DependencyProperty SlugProperty = Source<string>(nameof(Slug));
    public static readonly DependencyProperty InvitationProperty = Source<string>(nameof(Invitation));
    public static readonly DependencyProperty SessionTokenProperty = Source<string>(nameof(SessionToken));
    public static readonly DependencyProperty SchemaProperty = Source<BdFormSchema>(nameof(Schema));
    public static readonly DependencyProperty OptionsProperty = Source<BdQuizOptions>(nameof(Options));

    private FormRoot? _root;
    private (BdClient?, string?, string?, string?, BdFormSchema?, BdQuizOptions?) _source;
    private BdQuizController? _quiz;
    private BdQuizPage? _page;
    private CancellationTokenSource? _loading;
    private QuizBody? _body;

    public BdQuiz()
    {
        Focusable = false;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        Loaded += (_, _) =>
        {
            Begin();
            Watch(true);
        };
        Unloaded += (_, _) => Watch(false);
    }

    private static DependencyProperty Source<T>(string name) => DependencyProperty.Register(
        name, typeof(T), typeof(BdQuiz), new PropertyMetadata(null, (quiz, _) => ((BdQuiz)quiz).Begin()));

    /// <summary>The quiz ended: sent, or out of time. What it holds depends on whether the business shows scores.</summary>
    public event EventHandler<BdQuizCompletion>? Submitted;

    /// <summary>Show your sign-in screen, then set <see cref="SessionToken"/>. Without a handler there's no button for it.</summary>
    public event EventHandler? SignInRequested;

    /// <summary>The invitation is for another account: sign this one out, then show your sign-in screen.</summary>
    public event EventHandler? SwitchAccountRequested;

    public BdClient? Client
    {
        get => (BdClient?)GetValue(ClientProperty);
        set => SetValue(ClientProperty, value);
    }

    /// <summary>A practice quiz: BusinessDash grades it, keeps no record, and it can be taken again.</summary>
    public string? Slug
    {
        get => (string?)GetValue(SlugProperty);
        set => SetValue(SlugProperty, value);
    }

    /// <summary>The token from an invite link (<c>/quiz-invite/{token}</c>), in place of a slug. Graded and recorded.</summary>
    public string? Invitation
    {
        get => (string?)GetValue(InvitationProperty);
        set => SetValue(InvitationProperty, value);
    }

    /// <summary>The signed-in customer's token, for an invitation that needs their account. A new one loads it again.</summary>
    public string? SessionToken
    {
        get => (string?)GetValue(SessionTokenProperty);
        set => SetValue(SessionTokenProperty, value);
    }

    /// <summary>
    /// A quiz that comes with the app, graded on this computer: its fields hold
    /// the answers. Each answer is checked as it goes.
    /// </summary>
    public BdFormSchema? Schema
    {
        get => (BdFormSchema?)GetValue(SchemaProperty);
        set => SetValue(SchemaProperty, value);
    }

    /// <summary>A quiz that comes with the app, with how it's taken: a time limit, results at the end, shuffled questions.</summary>
    public BdQuizOptions? Options
    {
        get => (BdQuizOptions?)GetValue(OptionsProperty);
        set => SetValue(OptionsProperty, value);
    }

    /// <summary>The quiz on screen: its questions, its answers and its clock. Null until it has loaded.</summary>
    public BdQuizController? Quiz => _quiz;

    public BdQuizWords Words { get; set; } = new();
    public bool ShowsHeader { get; set; } = true;

    /// <inheritdoc cref="BdForm.Scrolls"/>
    public bool Scrolls { get; set; } = true;

    /// <summary>A practice quiz: ask only this many questions.</summary>
    public int? QuestionLimit { get; set; }

    /// <summary>A practice quiz: always this order. Null shuffles each run, when the quiz shuffles.</summary>
    public string? Seed { get; set; }

    internal void RequestSignIn() => SignInRequested?.Invoke(this, EventArgs.Empty);

    private void Watch(bool looking)
    {
        if (_quiz is null) return;
        _quiz.Changed -= OnChanged;
        if (looking) _quiz.Changed += OnChanged;
        _quiz.Resting = !looking;
    }

    private void Begin()
    {
        var source = (Client, Slug, Invitation, SessionToken, Schema, Options);
        // A quiz in a tab that was shown again goes on where it was.
        if (!IsLoaded || (_root is not null && source == _source)) return;
        _source = source;
        Reload();
    }

    private void Reload()
    {
        _loading?.Cancel();
        Watch(false);
        if (_quiz is not null) _quiz.Done -= OnDone;
        _quiz?.Dispose();
        (_quiz, _page, _body) = (null, null, null);
        _root ??= new FormRoot(Scrolls);
        Content = _root;
        _root.Show();

        var options = Options
            ?? (Schema is { } schema ? new BdQuizOptions { Fields = schema.Fields, FeedbackMode = BdQuizFeedbackMode.Immediate, AllowDontKnow = true, Words = Words } : null);
        if (options is not null)
        {
            var header = Schema is { Title.Length: > 0 } about ? new BdQuizPage.PageHeader(Words.PracticeEyebrow, about.Title, about.Description, []) : null;
            Take(new BdQuizPage(header), new BdQuizController(options));
        }
        else if (Client is { } client && (!string.IsNullOrEmpty(Invitation) || !string.IsNullOrEmpty(Slug)))
        {
            _loading = new CancellationTokenSource();
            _ = LoadAsync(new BdQuizzes(client, SessionToken), _root, _loading.Token);
        }
    }

    private async Task LoadAsync(BdQuizzes quizzes, FormRoot root, CancellationToken cancel)
    {
        root.Show(Look.Text(Words.Loading, Theme.Quiet), new ProgressBar { IsIndeterminate = true, Height = 4 }.Named(Words.Loading).Below(12));
        try
        {
            var (page, quiz) = string.IsNullOrEmpty(Invitation)
                ? await PracticeAsync(quizzes, Slug!, cancel)
                : await InvitedAsync(quizzes, Invitation, cancel);
            if (!cancel.IsCancellationRequested) Take(page, quiz);
            else quiz?.Dispose();
        }
        catch (Exception error)
        {
            if (cancel.IsCancellationRequested) return;
            var problem = Look.Live(Theme.Bad, urgent: true).Below(8);
            root.Show(
                Look.Heading(Words.LoadFailed, 1.2, AutomationHeadingLevel.Level2), problem, Look.Button(Words.TryAgain, Reload).Below(16));
            // BD's own words, or why it can't be reached. Anything else is ours, and no help to a visitor.
            problem.Say(error is BdException ? error.Message : null);
        }
    }

    private async Task<(BdQuizPage, BdQuizController?)> InvitedAsync(BdQuizzes quizzes, string token, CancellationToken cancel)
    {
        BdQuizInvitation? invitation = null;
        try
        {
            invitation = await quizzes.InvitationAsync(token, cancel);
        }
        catch (BdFormsException error) when (error.Status == 404)
        {
            // The page says it isn't a valid invitation.
        }

        var page = BdQuizPage.Invitation(invitation, Words);
        if (invitation is null || page.Gate is not null) return (page, null);
        var options = invitation.Options(SignInRequested is null ? null : SignInHere, Words);
        return (page, new BdQuizController(options, quizzes.InvitationBackend(token), invitation.Initial()));
    }

    private async Task<(BdQuizPage, BdQuizController?)> PracticeAsync(BdQuizzes quizzes, string slug, CancellationToken cancel)
    {
        var practice = await quizzes.PracticeAsync(slug, cancel);
        return (BdQuizPage.Practice(practice, Words), new BdQuizController(practice.Options(Seed, QuestionLimit, Words), quizzes.PracticeBackend(slug)));
    }

    private void Take(BdQuizPage page, BdQuizController? quiz)
    {
        (_page, _quiz) = (page, quiz);
        var parts = new List<UIElement>();
        if (ShowsHeader && page.Header is { } header) parts.Add(Header(header));
        if (page.Gate is { } gate) parts.Add(Gate(gate));
        if (quiz is not null)
        {
            _body = new QuizBody(this, quiz, _root!);
            parts.Add(_body.View);
            quiz.Done += OnDone;
            Watch(IsLoaded);
        }

        _root!.Show([.. parts]);
        _root.Enter = _body is null ? null : _body.DoMain;
        _body?.Draw();
    }

    private void OnDone(object? sender, BdQuizCompletion completion) => Submitted?.Invoke(this, completion);

    private void OnChanged(object? sender, EventArgs e)
    {
        if (Dispatcher.CheckAccess()) _body?.Draw();
        else Dispatcher.BeginInvoke(DispatcherPriority.Normal, () => _body?.Draw());
    }

    private static FrameworkElement Header(BdQuizPage.PageHeader header)
    {
        var facts = new Flow();
        foreach (var fact in header.Facts) facts.Children.Add(Look.Card(Look.Text(fact), 6));
        return new StackPanel { Margin = new Thickness(0, 0, 0, 24) }.With(
            Look.Text(header.Eyebrow, Theme.AccentText, weight: FontWeights.SemiBold),
            Look.Heading(header.Title, 1.7, AutomationHeadingLevel.Level1).Below(4),
            header.Description is null ? null : Look.Text(header.Description, Theme.Quiet).Below(6),
            header.Facts.Count == 0 ? null : new Border { Child = facts }.Below(12));
    }

    private FrameworkElement Gate(BdQuizPage.PageGate gate)
    {
        var account = gate.Kind is BdQuizGateKind.SignIn or BdQuizGateKind.SwitchAccount;
        var handler = gate.Action?.Id switch
        {
            BdQuizGateKind.SignIn => SignInRequested,
            BdQuizGateKind.SwitchAccount => SwitchAccountRequested,
            _ => null,
        };
        var words = Look.Live(Theme.Text).Below(8);
        var card = Look.Card(new StackPanel().With(
            Pictures.Glyph(account ? Pictures.Lock : Pictures.Warning, 24, account ? Theme.AccentText : Theme.Quiet),
            gate.Title is null ? null : Look.Heading(gate.Title, 1.2, AutomationHeadingLevel.Level2).Below(8),
            words,
            gate.Action is null || handler is null ? null : Look.MainButton(Look.Text(gate.Action.Label), () => handler(this, EventArgs.Empty)).Named(gate.Action.Label).Below(16)));
        words.Say(gate.Body);
        return card;
    }
}
