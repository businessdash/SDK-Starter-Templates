using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using BusinessDash.SignIn;

namespace BusinessDash.Wpf;

/// <summary>
/// The sign-in screen: sign in, create an account, the emailed code, forgot password,
/// and the "Continue with …" buttons the business offers. The name and the colours come
/// from the business's branding; everything else follows the app's theme. What it does is
/// <see cref="BdSignInModel"/>'s.
/// </summary>
/// <example><code>
/// &lt;bd:BdSignIn Backend="{Binding Backend}" Client="{Binding Client}" SignedIn="OnSignedIn" /&gt;
/// </code></example>
/// <remarks>Set the properties before it's shown: they're read once.</remarks>
public class BdSignIn : UserControl
{
    public static readonly DependencyProperty BackendProperty = DependencyProperty.Register(
        nameof(Backend), typeof(IBdSignInBackend), typeof(BdSignIn),
        new PropertyMetadata(null, (screen, _) => ((BdSignIn)screen).Begin()));

    public static readonly DependencyProperty ClientProperty = DependencyProperty.Register(
        nameof(Client), typeof(BdClient), typeof(BdSignIn),
        new PropertyMetadata(null, (screen, e) => ((BdSignIn)screen)._logo.Client = (BdClient?)e.NewValue));

    /// <summary>The theme's text colour. Light text is a dark theme.</summary>
    private static readonly DependencyProperty InkProperty = DependencyProperty.Register(
        "Ink", typeof(Brush), typeof(BdSignIn),
        new PropertyMetadata(null, (screen, _) => ((BdSignIn)screen).Refresh()));

    private readonly BdLogo _logo = new()
    {
        MaxHeight = 64, MaxWidth = 240, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 16),
    };
    private readonly Dictionary<BdSignInBox, Box> _boxes = [];
    private readonly Dictionary<BdOAuthProvider, BrandButton> _providerButtons = [];
    private readonly TextBlock _title = new() { FontSize = 28, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _subtitle = Words(new Thickness(0, 4, 0, 0));
    private readonly TextBlock _problem = Words(new Thickness(0, 12, 0, 0));
    private readonly TextBlock _notice = Words(new Thickness(0, 12, 0, 0));
    private readonly TextBlock _waiting = Words(new Thickness(0));
    private readonly StackPanel _wait = new() { Margin = new Thickness(0, 12, 0, 0) };
    private readonly StackPanel _providers = new();
    private readonly Grid _or = new() { Margin = new Thickness(0, 16, 0, 0) };
    private readonly BrandButton _submit = new() { Margin = new Thickness(0, 16, 0, 0), IsDefault = true };
    private readonly Button _forgot;
    private readonly Button _create;
    private readonly Button _have;
    private readonly Button _resend;
    private readonly Button _back;
    private readonly Button _cancel;
    private BdSignInModel? _model;
    private BdSignInStep _shown;
    private bool _drawing;

    public BdSignIn()
    {
        Focusable = false;
        _forgot = Link(model => model.ShowForgot());
        _create = Link(model => model.ShowCreateAccount());
        _have = Link(model => model.ShowSignIn());
        _resend = Link(model => _ = model.ResendAsync());
        _back = Link(model => model.ShowSignIn());
        _cancel = Link(model => model.CancelBrowser());
        _submit.Click += (_, _) => _ = _model?.SubmitAsync();
        AutomationProperties.SetHeadingLevel(_title, AutomationHeadingLevel.Level1);
        AutomationProperties.SetLiveSetting(_problem, AutomationLiveSetting.Assertive);
        AutomationProperties.SetLiveSetting(_notice, AutomationLiveSetting.Polite);
        AutomationProperties.SetLiveSetting(_waiting, AutomationLiveSetting.Polite);

        var column = new StackPanel { MaxWidth = 420, Margin = new Thickness(24) };
        column.Children.Add(_logo);
        column.Children.Add(_title);
        column.Children.Add(_subtitle);
        foreach (var box in Enum.GetValues<BdSignInBox>())
        {
            var view = _boxes[box] = new Box(this, box);
            column.Children.Add(view);
        }

        column.Children.Add(_problem);
        column.Children.Add(_notice);
        column.Children.Add(_submit);
        foreach (var link in new[] { _forgot, _create, _have, _resend, _back }) column.Children.Add(link);
        column.Children.Add(_or);
        column.Children.Add(_providers);
        _wait.Children.Add(_waiting);
        _wait.Children.Add(_cancel);
        column.Children.Add(_wait);
        Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Content = column };

        SetResourceReference(InkProperty, "TextFillColorPrimaryBrush");
        Loaded += (_, _) => Begin();
        Unloaded += (_, _) => _model?.CancelBrowser();
    }

    /// <summary>They're in. Keep the session's token somewhere encrypted.</summary>
    public event EventHandler<BdSignInSession>? SignedIn;

    /// <summary><see cref="BdServerSignInBackend.BusinessDash"/>, or your own.</summary>
    public IBdSignInBackend? Backend
    {
        get => (IBdSignInBackend?)GetValue(BackendProperty);
        set => SetValue(BackendProperty, value);
    }

    /// <summary>Shows the business's logo at the top, when <see cref="Logo"/> isn't set.</summary>
    public BdClient? Client
    {
        get => (BdClient?)GetValue(ClientProperty);
        set => SetValue(ClientProperty, value);
    }

    /// <summary>Your own logo, in place of the business's.</summary>
    public object? Logo { get; set; }

    /// <summary>Empty: the business's name as BusinessDash knows it.</summary>
    public string BrandName { get; set; } = "";
    public string? Tagline { get; set; }

    /// <summary>Which of the providers BusinessDash offers to show. Null shows them all, and an empty list none.</summary>
    public IReadOnlyCollection<BdOAuthProvider>? Providers { get; set; }
    public BdSignInStep Start { get; set; } = BdSignInStep.SignIn;
    public BdSignInStrings Strings { get; set; } = new();

    private void Begin()
    {
        if (!IsLoaded || _model is not null || Backend is not { } backend) return;
        if (Logo is not null)
        {
            _logo.Client = null;
            _logo.Content = Logo;
        }

        var model = _model = new BdSignInModel(backend, BrandName, Tagline, Providers, Start, Strings);
        _shown = model.Step;
        model.PropertyChanged += OnModelChanged;
        model.SignedIn += (_, session) => SignedIn?.Invoke(this, session);
        model.FocusRequested += (_, box) => FocusSoon(box);

        _forgot.Content = Strings.ForgotPassword;
        _create.Content = Strings.NoAccount;
        _have.Content = Strings.HaveAccount;
        _resend.Content = Strings.ResendCode;
        _back.Content = Strings.BackToSignIn;
        _cancel.Content = Strings.Cancel;
        _or.Children.Clear();
        _or.Children.Add(new TextBlock { Text = Strings.Or, HorizontalAlignment = HorizontalAlignment.Center });
        Refresh();
        FocusSoon(model.Boxes[0]);
        _ = model.LoadAsync();
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        Refresh();
        if (_model is not { } model || model.Step == _shown) return;
        // A new step starts at its first box.
        _shown = model.Step;
        FocusSoon(model.Boxes[0]);
    }

    /// <summary>After this round of layout: a box that was hidden can't take the keyboard yet.</summary>
    private void FocusSoon(BdSignInBox box) =>
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => _boxes[box].TakeFocus());

    private void Refresh()
    {
        if (_model is not { } model || _drawing) return;
        _drawing = true;
        var ink = GetValue(InkProperty) as Brush ?? SystemColors.WindowTextBrush;
        var dark = ink is SolidColorBrush { Color: var text } && new BdColor(text.R, text.G, text.B).Luminance > 0.5;
        var palette = BdSignInPalette.From(model.Options.PrimaryColor, model.Options.SecondaryColor);
        var step = model.Step;

        _title.Text = model.Title;
        Say(_subtitle, model.Subtitle);
        foreach (var (box, view) in _boxes) view.Draw(model, model.Boxes.Contains(box));
        Say(_problem, model.Problem);
        _problem.SetResourceReference(ForegroundProperty, "SystemFillColorCriticalBrush");
        Say(_notice, model.Notice);

        _submit.Content = new TextBlock { Text = model.SubmitLabel, FontSize = 16, FontWeight = FontWeights.SemiBold };
        AutomationProperties.SetName(_submit, model.SubmitLabel);
        _submit.IsEnabled = model.Idle;
        var typing = model.OffersPassword || step == BdSignInStep.Code;
        ShowIf(_submit, typing);
        if (palette is null)
        {
            _submit.SetResourceReference(BackgroundProperty, "AccentFillColorDefaultBrush");
            _submit.SetResourceReference(ForegroundProperty, "TextOnAccentFillColorPrimaryBrush");
        }
        else
        {
            _submit.Background = Brush(palette.Accent);
            _submit.Foreground = Brush(palette.OnAccent);
        }

        foreach (var link in new[] { _forgot, _create, _have, _resend, _back, _cancel })
        {
            link.IsEnabled = model.Idle || link == _cancel;
            if (palette is null) link.SetResourceReference(ForegroundProperty, "AccentTextFillColorPrimaryBrush");
            else link.Foreground = Brush(palette.Link(dark));
        }

        ShowIf(_forgot, step == BdSignInStep.SignIn && model.OffersPassword);
        ShowIf(_create, step == BdSignInStep.SignIn && model.OffersPassword);
        ShowIf(_have, step == BdSignInStep.CreateAccount);
        ShowIf(_resend, step == BdSignInStep.Code);
        ShowIf(_back, step is BdSignInStep.Forgot or BdSignInStep.Code);

        var providers = model.Providers;
        foreach (var provider in providers.Where(provider => !_providerButtons.ContainsKey(provider)))
        {
            var button = _providerButtons[provider] = new BrandButton { Margin = new Thickness(0, 12, 0, 0) };
            button.Click += (_, _) => _ = _model?.ContinueWithAsync(provider);
            _providers.Children.Add(button);
        }

        foreach (var (provider, button) in _providerButtons)
        {
            ShowIf(button, providers.Contains(provider));
            button.IsEnabled = model.Idle;
            if (button.Tag is not (bool drawn, Brush with) || drawn != dark || with != ink)
            {
                button.Draw(provider, Strings.ContinueWith(provider), dark, ink);
                button.Tag = (dark, ink);
            }
        }

        ShowIf(_or, providers.Count > 0 && typing);
        ShowIf(_wait, model.WaitingForBrowser);
        Say(_waiting, model.WaitingForBrowser ? Strings.OAuthWaiting : null);
        _drawing = false;
    }

    private Button Link(Action<BdSignInModel> act)
    {
        // 32 high at least, like every other button, whatever the font.
        var link = new Button { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0), MinHeight = 32 };
        link.Style = LinkStyle;
        link.SetResourceReference(FocusVisualStyleProperty, "DefaultControlFocusVisualStyle");
        link.Click += (_, _) =>
        {
            if (_model is { } model) act(model);
        };
        return link;
    }

    private static readonly Style LinkStyle = MakeLinkStyle();

    /// <summary>Words that act: underlined, with nothing drawn around them.</summary>
    private static Style MakeLinkStyle()
    {
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(Content))
        {
            RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent,
        });
        text.SetValue(TextBlock.TextDecorationsProperty, TextDecorations.Underline);
        text.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
        text.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        // Room to click, and a background so the gaps between letters count.
        var room = new FrameworkElementFactory(typeof(Border));
        room.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        room.SetValue(Border.PaddingProperty, new Thickness(0, 6, 0, 6));
        room.AppendChild(text);
        return new Style(typeof(Button))
        {
            Setters =
            {
                new Setter(TemplateProperty, new ControlTemplate(typeof(Button)) { VisualTree = room }),
                new Setter(CursorProperty, Cursors.Hand),
            },
            Triggers =
            {
                new Trigger { Property = IsEnabledProperty, Value = false, Setters = { new Setter(OpacityProperty, 0.5) } },
            },
        };
    }

    private static TextBlock Words(Thickness margin) => new() { TextWrapping = TextWrapping.Wrap, Margin = margin };

    private static void ShowIf(UIElement element, bool shows) =>
        element.Visibility = shows ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Shows the words, or hides the line. A line marked live is read out when they change.</summary>
    private static void Say(TextBlock line, string? words)
    {
        ShowIf(line, !string.IsNullOrEmpty(words));
        if (line.Text == (words ?? "")) return;
        line.Text = words ?? "";
        if (line.Text.Length > 0 && AutomationProperties.GetLiveSetting(line) != AutomationLiveSetting.Off)
        {
            UIElementAutomationPeer.CreatePeerForElement(line)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
    }

    private static SolidColorBrush Brush(BdColor color)
    {
        var brush = new SolidColorBrush(Color.FromRgb(color.R, color.G, color.B));
        brush.Freeze();
        return brush;
    }

    /// <summary>One box: its label, the box, and what's wrong with it or the rule it has.</summary>
    private sealed class Box : StackPanel
    {
        private readonly BdSignIn _screen;
        private readonly BdSignInBox _box;
        private readonly Label _label = new() { Padding = new Thickness(0, 0, 0, 4) };
        private readonly TextBox _text = new() { MinHeight = 36, VerticalContentAlignment = VerticalAlignment.Center };
        private readonly PasswordBox? _password;
        private readonly Button? _show;
        private readonly TextBlock _error = Words(new Thickness(0, 4, 0, 0));
        private readonly TextBlock _hint = Words(new Thickness(0, 4, 0, 0));
        private bool _shown;
        private bool _filling;

        public Box(BdSignIn screen, BdSignInBox box)
        {
            _screen = screen;
            _box = box;
            Margin = new Thickness(0, 16, 0, 0);
            Children.Add(_label);
            _text.TextChanged += (_, _) => Typed(_text.Text);
            _text.LostKeyboardFocus += Left;
            _error.SetResourceReference(TextBlock.ForegroundProperty, "SystemFillColorCriticalBrush");
            _hint.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            AutomationProperties.SetLiveSetting(_error, AutomationLiveSetting.Polite);
            if (box is BdSignInBox.Password or BdSignInBox.NewPassword)
            {
                _password = new PasswordBox { MinHeight = 36, VerticalContentAlignment = VerticalAlignment.Center };
                _password.PasswordChanged += (_, _) => Typed(_password.Password);
                _password.LostKeyboardFocus += Left;
                _show = new Button { Margin = new Thickness(8, 0, 0, 0), MinHeight = 36 };
                _show.Click += (_, _) => Toggle();
                var row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition());
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                Grid.SetColumn(_show, 1);
                _text.Visibility = Visibility.Collapsed;
                row.Children.Add(_password);
                row.Children.Add(_text);
                row.Children.Add(_show);
                Children.Add(row);
            }
            else
            {
                Children.Add(_text);
            }

            if (box == BdSignInBox.Email)
            {
                _text.InputScope = new InputScope { Names = { new InputScopeName(InputScopeNameValue.EmailSmtpAddress) } };
            }
            else if (box == BdSignInBox.Code)
            {
                _text.InputScope = new InputScope { Names = { new InputScopeName(InputScopeNameValue.Digits) } };
                _text.FontSize = 20;
            }

            Children.Add(_error);
            Children.Add(_hint);
        }

        private Control Input => _password is not null && !_shown ? _password : _text;

        public void TakeFocus()
        {
            if (IsVisible) Input.Focus();
        }

        public void Draw(BdSignInModel model, bool shows)
        {
            ShowIf(this, shows && (model.OffersPassword || model.Step == BdSignInStep.Code));
            _label.Content = model.Label(_box);
            _label.Target = Input;
            var (value, error, hint) = (model.Value(_box), model.Error(_box), model.Hint(_box));
            // Only when it differs: setting the text moves the cursor.
            _filling = true;
            if (_text.Text != value)
            {
                _text.Text = value;
                _text.CaretIndex = value.Length;
            }

            if (_password is not null && _password.Password != value) _password.Password = value;
            _filling = false;
            Say(_error, error);
            Say(_hint, error is null ? hint : null);
            foreach (var input in new Control?[] { _text, _password }.OfType<Control>())
            {
                AutomationProperties.SetName(input, model.Label(_box));
                AutomationProperties.SetHelpText(input, error ?? hint ?? "");
            }

            if (_show is not null)
            {
                _show.Content = _shown ? model.Strings.Hide : model.Strings.Show;
                AutomationProperties.SetName(_show, $"{_show.Content} {model.Label(_box)}");
            }
        }

        private void Typed(string value)
        {
            if (!_filling) _screen._model?.Type(_box, value);
        }

        private void Left(object sender, KeyboardFocusChangedEventArgs e)
        {
            // Not when the window itself loses the keyboard: they're looking up the code.
            if (e.NewFocus is not null && e.NewFocus != _show) _screen._model?.Leave(_box);
        }

        private void Toggle()
        {
            _shown = !_shown;
            _text.Visibility = _shown ? Visibility.Visible : Visibility.Collapsed;
            _password!.Visibility = _shown ? Visibility.Collapsed : Visibility.Visible;
            _screen.Refresh();
            Input.Focus();
        }
    }
}
