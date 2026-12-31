using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using BusinessDash.Forms;

namespace BusinessDash.Wpf;

/// <summary>
/// A BusinessDash form in Windows' own controls. Give it a client and a form's
/// slug: it loads the form, applies its conditions, calculations and rules as
/// the visitor answers, uploads files, and submits.
/// </summary>
/// <example><code>
/// &lt;bd:BdForm Client="{Binding Client}" Slug="contact" Submitted="OnSubmitted" /&gt;
/// </code></example>
/// <remarks>
/// <para>
/// It fits whatever space it gets, from 320 units wide up: columns stack by the
/// form's own width, and it scrolls down but never sideways. It follows the
/// app's theme, text size and high contrast. To change a color, put a brush in
/// its Resources under the Fluent theme's key, such as
/// <c>AccentFillColorDefaultBrush</c>.
/// </para>
/// <para>
/// Set the plain properties before it's shown: they're read when the form is
/// drawn. For a UI of your own over the same rules, use
/// <see cref="BdFormController"/>.
/// </para>
/// </remarks>
public class BdForm : ContentControl
{
    public static readonly DependencyProperty ClientProperty = Source<BdClient>(nameof(Client));
    public static readonly DependencyProperty SlugProperty = Source<string>(nameof(Slug));
    public static readonly DependencyProperty SchemaProperty = Source<BdFormSchema>(nameof(Schema));
    public static readonly DependencyProperty ControllerProperty = Source<BdFormController>(nameof(Controller));

    public static readonly DependencyProperty SessionTokenProperty = DependencyProperty.Register(
        nameof(SessionToken), typeof(string), typeof(BdForm),
        // What's typed stays when someone signs in halfway.
        new PropertyMetadata(null, (form, e) =>
        {
            if (((BdForm)form)._backend is { } backend) backend.SessionToken = (string?)e.NewValue;
        }));

    private enum Phase
    {
        None,
        Loading,
        Failed,
        Filling,
        Sent,
    }

    private FormRoot? _root;
    private BdFormController? _form;
    private BdPackageFormsBackend? _backend;
    private (BdClient?, string?, BdFormSchema?, BdFormController?) _source;
    private FormBody? _body;
    private Phase _phase;
    private Window? _window;
    private bool _drawing;
    private bool _again;

    public BdForm()
    {
        Focusable = false;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        Loaded += (_, _) =>
        {
            _window = Window.GetWindow(this);
            if (_window is not null) _window.Closing += OnWindowClosing;
            Begin();
        };
        Unloaded += (_, _) =>
        {
            if (_window is not null) _window.Closing -= OnWindowClosing;
            _window = null;
        };
    }

    private static DependencyProperty Source<T>(string name) => DependencyProperty.Register(
        name, typeof(T), typeof(BdForm), new PropertyMetadata(null, (form, _) => ((BdForm)form).Begin()));

    /// <summary>The form was sent.</summary>
    public event EventHandler<BdSubmitSuccess>? Submitted;

    public BdClient? Client
    {
        get => (BdClient?)GetValue(ClientProperty);
        set => SetValue(ClientProperty, value);
    }

    /// <summary>The form's slug, from the dashboard.</summary>
    public string? Slug
    {
        get => (string?)GetValue(SlugProperty);
        set => SetValue(SlugProperty, value);
    }

    /// <summary>The signed-in customer's token, for a form that lists records only customers may see.</summary>
    public string? SessionToken
    {
        get => (string?)GetValue(SessionTokenProperty);
        set => SetValue(SessionTokenProperty, value);
    }

    /// <summary>A form that comes with the app, in place of a client and slug. It checks answers and sends them nowhere.</summary>
    public BdFormSchema? Schema
    {
        get => (BdFormSchema?)GetValue(SchemaProperty);
        set => SetValue(SchemaProperty, value);
    }

    /// <summary>A form you run yourself: to fill in answers, read them, or send them to your own server.</summary>
    public BdFormController? Controller
    {
        get => (BdFormController?)GetValue(ControllerProperty);
        set => SetValue(ControllerProperty, value);
    }

    /// <summary>The form on screen: its answers, its step and its errors. Null until there's something to show.</summary>
    public BdFormController? Form => _form;

    public BdFormStrings Strings { get; set; } = new();
    public BdFieldRenderers? Renderers { get; set; }
    public BdSubmitOptions SubmitOptions { get; set; } = new();

    /// <inheritdoc cref="BdFormController.PaymentHandler"/>
    public Func<BdPaymentIntent, BdFormField, CancellationToken, Task<string>>? PaymentHandler { get; set; }

    /// <summary>Where the form's icons come from.</summary>
    public string IconHost { get; set; } = "https://businessdash.us";

    /// <summary>After a required field's label. Empty to leave it out.</summary>
    public string RequiredMarker { get; set; } = " *";

    /// <summary>Each question on a card of its own.</summary>
    public bool Grouped { get; set; }
    public bool ShowsTitle { get; set; } = true;
    public bool ShowsDescription { get; set; } = true;
    public bool ShowsProgress { get; set; } = true;

    /// <summary>The form scrolls itself. False inside a page that already scrolls: it's then as tall as it needs.</summary>
    public bool Scrolls { get; set; } = true;

    /// <summary>In place of the thank-you after it's sent.</summary>
    public UIElement? SuccessContent { get; set; }

    /// <summary>
    /// Whether it's fine to leave. Asks first when the form wants that and
    /// something is typed. Closing the window asks by itself; call this before
    /// you move to another page.
    /// </summary>
    public bool ConfirmLeave()
    {
        if (_form is not { IsDirty: true, IsSubmitted: false } form || form.Settings.ExitConfirm is not { Enabled: true } confirm) return true;
        var words = string.IsNullOrEmpty(confirm.Message) ? Strings.ExitMessage : confirm.Message;
        var owner = Window.GetWindow(this);
        var answer = owner is null
            ? MessageBox.Show(words, Strings.ExitTitle, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No)
            : MessageBox.Show(owner, words, Strings.ExitTitle, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        return answer == MessageBoxResult.Yes;
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (!e.Cancel && !ConfirmLeave()) e.Cancel = true;
    }

    private void Begin()
    {
        var source = (Client, Slug, Schema, Controller);
        // Loaded comes again when a tab is shown again: the answers are still here.
        if (!IsLoaded || (_root is not null && source == _source)) return;
        _source = source;
        if (_form is not null)
        {
            _form.Changed -= OnChanged;
            _form.Succeeded -= OnSucceeded;
        }

        _backend = null;
        _form = Controller
            ?? (Schema is { } schema ? new BdFormController(schema, new BdLocalFormsBackend(schema))
            : Client is { } client && !string.IsNullOrEmpty(Slug)
                ? new BdFormController(Slug, _backend = new BdPackageFormsBackend(client, SessionToken))
                : null);
        _root ??= new FormRoot(Scrolls);
        Content = _root;
        _phase = Phase.None;
        _root.Show();
        if (_form is not { } form) return;
        form.Messages = Strings.Messages;
        if (Controller is null)
        {
            form.SubmitOptions = SubmitOptions;
            form.PaymentHandler = PaymentHandler;
        }

        form.Changed += OnChanged;
        form.Succeeded += OnSucceeded;
        Draw();
        _ = form.LoadAsync();
    }

    private void OnSucceeded(object? sender, BdSubmitSuccess result) => Submitted?.Invoke(this, result);

    private void OnChanged(object? sender, EventArgs e)
    {
        // A backend of the app's own can come back on another thread.
        if (Dispatcher.CheckAccess()) Draw();
        else Dispatcher.BeginInvoke(DispatcherPriority.Normal, Draw);
    }

    private void Draw()
    {
        // Drawing can change a control, and that the form: finish, then draw what it is now.
        if (_drawing)
        {
            _again = true;
            return;
        }

        _drawing = true;
        try
        {
            do
            {
                _again = false;
                DrawOnce();
            }
            while (_again);
        }
        finally
        {
            _drawing = false;
        }
    }

    private void DrawOnce()
    {
        if (_form is not { } form || _root is not { } root) return;
        var state = form.State;
        var phase = state.Status switch
        {
            BdLoadStatus.Failed => Phase.Failed,
            BdLoadStatus.Ready => state.Result is BdSubmitSuccess ? Phase.Sent : Phase.Filling,
            _ => Phase.Loading,
        };
        if (phase != _phase)
        {
            _phase = phase;
            _body = null;
            switch (phase)
            {
                case Phase.Loading:
                    root.Show(
                        Look.Text(Strings.Loading, Theme.Quiet), new ProgressBar { IsIndeterminate = true, Height = 4 }.Named(Strings.Loading).Below(12));
                    break;
                case Phase.Failed:
                    var problem = Look.Live(Theme.Bad, urgent: true).Below(8);
                    root.Show(
                        Look.Heading(Strings.LoadFailed, 1.2, AutomationHeadingLevel.Level2), problem,
                        Look.Button(Strings.Retry, () => _ = form.LoadAsync()).Below(16));
                    problem.Say(state.LoadError);
                    break;
                case Phase.Sent:
                    ShowThanks(form, root);
                    break;
                default:
                    _body = new FormBody(this, new FormHost(form, this), root);
                    break;
            }
        }

        _body?.Draw();
    }

    private void ShowThanks(BdFormController form, FormRoot root)
    {
        root.ToTop();
        if (SuccessContent is { } own)
        {
            root.Show(own);
            return;
        }

        var words = Look.Live(Theme.Text).Below(8);
        var again = Look.Button(Strings.SubmitAnother, form.Reset).Below(20);
        root.Show(Pictures.Glyph(Pictures.Check, 40, Theme.Good), Look.Heading(Strings.SuccessTitle, 1.5, AutomationHeadingLevel.Level2).Below(12), words, again);
        words.Say(Strings.SuccessMessage);
        // The button that was pressed is gone.
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => again.Focus());
    }
}

/// <summary>A form being filled in: its title, its questions, and the buttons under them.</summary>
internal sealed class FormBody
{
    private readonly BdForm _view;
    private readonly FormHost _host;
    private readonly FormRoot _root;
    private readonly Border _step = new();
    private readonly ProgressBar _progress = new() { Height = 6, Minimum = 0 };
    private readonly TextBlock _where = Look.Live(Theme.Quiet).Below(6);
    private readonly StackPanel _progressView;
    private readonly TextBlock _failure = Look.Live(Theme.Bad, urgent: true);
    private readonly TextBlock _coupon = Look.Text(null);
    private readonly TextBlock _finePrint = Look.Text(null, Theme.Quiet).Below(4);
    private readonly StackPanel _couponView;
    private readonly TextBlock _goWords = Look.Text(null);
    private readonly Button _go;
    private readonly Button _back;
    private FormTree? _tree;
    private string? _shown;
    private int _attempts;

    internal FormBody(BdForm view, FormHost host, FormRoot root)
    {
        (_view, _host, _root) = (view, host, root);
        var schema = Form.State.Schema!;
        _progressView = new StackPanel { Margin = new Thickness(0, 0, 0, 24) }.With(_progress, _where);
        _couponView = new StackPanel { Margin = new Thickness(0, 0, 0, 16) }.With(_coupon, _finePrint);
        _failure.Margin = new Thickness(0, 0, 0, 16);
        _attempts = Form.State.ErrorAttempts;

        _go = Look.MainButton(_goWords, Go);
        _go.HorizontalAlignment = HorizontalAlignment.Stretch;
        _back = Look.Button(host.Strings.Back, Form.Back);
        _back.HorizontalAlignment = HorizontalAlignment.Stretch;
        var parts = new List<UIElement>();
        if (view.ShowsTitle && !string.IsNullOrEmpty(schema.Title))
        {
            var title = Look.Heading(schema.Title, 1.7, AutomationHeadingLevel.Level1);
            title.Margin = new Thickness(0, 0, 0, 8);
            parts.Add(title);
        }

        if (view.ShowsDescription && !string.IsNullOrEmpty(schema.Description))
        {
            var words = Look.Text(schema.Description, Theme.Quiet);
            words.Margin = new Thickness(0, 0, 0, 20);
            parts.Add(words);
        }

        parts.AddRange([_progressView, _step, _failure.Below(24), _couponView, new Columns(120).With(_back, _go).Below(8)]);
        root.Show([.. parts]);
        root.Enter = Go;
    }

    private BdFormController Form => _host.Form;

    private void Go()
    {
        // The button stays where it is while sending, so the focus does too.
        if (Form.State.IsSubmitting) return;
        if (Form.IsConsecutive && !Form.IsLastStep) Form.Next();
        else _ = Form.SubmitAsync();
    }

    internal void Draw()
    {
        var strings = _host.Strings;
        var state = Form.State;
        DrawStep();
        _tree!.Draw();

        var progress = _view.ShowsProgress && BdFormView.ShowsProgress(Form);
        _progressView.ShowIf(progress);
        if (progress)
        {
            _progress.Maximum = Form.StepCount;
            _progress.Value = Form.CurrentStep + 1;
            var where = $"{string.Format(null, strings.StepOf, Form.CurrentStep + 1, Form.StepCount)} · {Form.StepTitle(Form.CurrentStep)}";
            _where.Say(where);
            _progress.Named(where);
        }

        _failure.Say(BdFormView.FailureText(state, strings));
        var coupon = BdFormView.Coupon(Form, strings);
        _couponView.ShowIf(coupon is not null);
        _coupon.Text = coupon?.Notice ?? "";
        _finePrint.Text = coupon?.FinePrint ?? "";
        _finePrint.ShowIf(_finePrint.Text.Length > 0);

        _back.ShowIf(Form.IsConsecutive && !Form.IsFirstStep);
        _back.IsEnabled = !state.IsSubmitting;
        _goWords.Text = Form.IsConsecutive && !Form.IsLastStep ? strings.Next : state.IsSubmitting ? strings.Sending : strings.Submit;
        _go.Named(_goWords.Text);

        if (state.ErrorAttempts == _attempts) return;
        _attempts = state.ErrorAttempts;
        if (BdFormView.FirstErrorKey(Form) is not { } key || _host.Places.GetValueOrDefault(key) is not { } place) return;
        place.BringIntoView();
        place.FocusFirst();
    }

    private void DrawStep()
    {
        // A form on one page keeps every question, shown or not. A step is
        // drawn when it's reached.
        var nodes = Form.VisibleFields;
        var key = Form.IsConsecutive ? $"{Form.CurrentStep}:{string.Join(' ', nodes.Select(node => node.Id))}" : "";
        if (_tree is not null && key == _shown) return;
        var moved = _tree is not null;
        _shown = key;
        _host.Places.Clear();
        _tree = new FormTree(_host, nodes, []);
        _step.Child = _tree;
        if (!moved) return;
        _root.ToTop();
        _tree.FocusFirst();
    }
}
