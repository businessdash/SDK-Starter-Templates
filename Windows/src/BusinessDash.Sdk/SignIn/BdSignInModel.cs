using System.ComponentModel;

namespace BusinessDash.SignIn;

/// <summary>The steps of the sign-in screen.</summary>
public enum BdSignInStep { SignIn, CreateAccount, Forgot, Code }

/// <summary>
/// What the sign-in screen does, without the screen: the steps, the boxes and
/// what's wrong with them, and every request. <c>BdSignIn</c> in BusinessDash.Wpf
/// draws it; draw your own over the same model if you like.
/// </summary>
public sealed class BdSignInModel : INotifyPropertyChanged
{
    /// <summary>What an emailed code is for. <c>Verify</c>: the email has to be
    /// confirmed before a password sign-in.</summary>
    private enum Purpose { SignUp, Reset, Verify }

    private readonly IBdSignInBackend _backend;
    private readonly IReadOnlyCollection<BdOAuthProvider>? _providers;
    private readonly Action<string>? _openBrowser;
    private readonly string _brandName;
    private readonly string? _tagline;

    private readonly Dictionary<BdSignInBox, string> _values = [];
    private readonly Dictionary<BdSignInBox, string> _errors = [];
    private readonly HashSet<BdSignInBox> _edited = [];
    private CancellationTokenSource? _browserWait;
    private Purpose _purpose;
    private BdCodeSent? _sent;
    private string _codeEmail = "";

    /// <param name="brandName">Empty: the business's name as BusinessDash knows it.</param>
    /// <param name="tagline">A line under the sign-in title.</param>
    /// <param name="providers">Which of the providers BusinessDash offers to show. Null shows
    /// them all, and an empty list none.</param>
    /// <param name="openBrowser">Tests pass their own; the app leaves it out.</param>
    public BdSignInModel(
        IBdSignInBackend backend,
        string brandName = "",
        string? tagline = null,
        IReadOnlyCollection<BdOAuthProvider>? providers = null,
        BdSignInStep start = BdSignInStep.SignIn,
        BdSignInStrings? strings = null,
        Action<string>? openBrowser = null)
    {
        _backend = backend;
        _brandName = brandName.Trim();
        _tagline = tagline;
        _providers = providers;
        _openBrowser = openBrowser;
        Strings = strings ?? new BdSignInStrings();
        Step = start == BdSignInStep.CreateAccount ? start : BdSignInStep.SignIn;
    }

    /// <summary>Raised with an empty name: read everything again.</summary>
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>They're in. Keep the session's token somewhere encrypted.</summary>
    public event EventHandler<BdSignInSession>? SignedIn;

    /// <summary>A box has something wrong with it and should take the keyboard.</summary>
    public event EventHandler<BdSignInBox>? FocusRequested;

    public BdSignInStrings Strings { get; }
    public BdSignInOptions Options { get; private set; } = new();
    public BdSignInStep Step { get; private set; }

    /// <summary>A request is running: the buttons are off.</summary>
    public bool Busy { get; private set; }
    public bool Idle => !Busy;

    /// <summary>A provider's sign-in is open in the browser. <see cref="CancelBrowser"/> gives up on it.</summary>
    public bool WaitingForBrowser => _browserWait is not null;

    public string? Problem { get; private set; }
    public string? Notice { get; private set; }

    /// <summary>The boxes this step shows, in order.</summary>
    public IReadOnlyList<BdSignInBox> Boxes => Step switch
    {
        BdSignInStep.SignIn => [BdSignInBox.Email, BdSignInBox.Password],
        BdSignInStep.CreateAccount =>
            [BdSignInBox.FirstName, BdSignInBox.LastName, BdSignInBox.Email, BdSignInBox.Password],
        BdSignInStep.Forgot => [BdSignInBox.Email],
        _ => _purpose == Purpose.Reset ? [BdSignInBox.Code, BdSignInBox.NewPassword] : [BdSignInBox.Code],
    };

    public string Value(BdSignInBox box) => _values.GetValueOrDefault(box, "");
    public string? Error(BdSignInBox box) => _errors.GetValueOrDefault(box);

    /// <summary>A rule shown under a box while there's nothing wrong with it.</summary>
    public string? Hint(BdSignInBox box) =>
        box == BdSignInBox.NewPassword || (box == BdSignInBox.Password && Step == BdSignInStep.CreateAccount)
            ? Strings.PasswordRule
            : null;

    public string Label(BdSignInBox box) => box switch
    {
        BdSignInBox.FirstName => Strings.FirstName,
        BdSignInBox.LastName => Strings.LastName,
        BdSignInBox.Email => Strings.Email,
        BdSignInBox.Password => Strings.Password,
        BdSignInBox.Code => Strings.Code,
        _ => Strings.NewPassword,
    };

    private string? Name => _brandName.Length > 0 ? _brandName : Options.Name?.Trim() is { Length: > 0 } name ? name : null;

    public string Title => Step switch
    {
        BdSignInStep.SignIn => Name is { } name ? string.Format(Strings.SignInTitle, name) : Strings.SignInTitleNoName,
        BdSignInStep.CreateAccount =>
            Name is { } name ? string.Format(Strings.CreateTitle, name) : Strings.CreateTitleNoName,
        BdSignInStep.Forgot => Strings.ForgotTitle,
        _ => Strings.CodeTitle,
    };

    public string? Subtitle => Step switch
    {
        BdSignInStep.SignIn => _tagline,
        BdSignInStep.CreateAccount =>
            Name is { } name ? string.Format(Strings.CreateSubtitle, name) : Strings.CreateSubtitleNoName,
        BdSignInStep.Forgot => Strings.ForgotSubtitle,
        _ => string.Format(_purpose == Purpose.Reset ? Strings.CodeResetSubtitle : Strings.CodeSubtitle, _codeEmail),
    };

    public string SubmitLabel => Step switch
    {
        BdSignInStep.SignIn => Strings.SignIn,
        BdSignInStep.CreateAccount => Strings.CreateAccount,
        BdSignInStep.Forgot => Strings.SendCode,
        _ => Strings.Confirm,
    };

    /// <summary>The "Continue with …" buttons to show on this step.</summary>
    public IReadOnlyList<BdOAuthProvider> Providers =>
        Step is BdSignInStep.SignIn or BdSignInStep.CreateAccount
            ? BdOAuthProviders.All.Where(Options.OAuth.Contains).ToList()
            : [];

    /// <summary>Forgot password and Create an account go with passwords.</summary>
    public bool OffersPassword => Options.Password;

    /// <summary>The business's name, colours and ways to sign in. The screen works without them.</summary>
    public async Task LoadAsync(CancellationToken cancel = default)
    {
        try
        {
            Options = (await _backend.OptionsAsync(cancel)).Allowing(_providers);
            Changed();
        }
        catch (Exception error) when (error is BdSignInException or OperationCanceledException)
        {
            // Email and password still work, and signing in says what's wrong.
        }
    }

    /// <summary>The person typed. A box already showing a message is checked again.</summary>
    public void Type(BdSignInBox box, string value)
    {
        if (box == BdSignInBox.Code) value = string.Concat(value.Where(char.IsAsciiDigit).Take(6));
        if (Value(box) == value) return;
        _values[box] = value;
        _edited.Add(box);
        if (_errors.ContainsKey(box)) SetError(box, Check(box));
        Changed();
        // The sixth digit is the last thing this step needs, unless there's a password to choose.
        if (box == BdSignInBox.Code && value.Length == 6 && _purpose != Purpose.Reset) _ = SubmitAsync();
    }

    /// <summary>The person left a box: check it, if they typed in it.</summary>
    public void Leave(BdSignInBox box)
    {
        if (!_edited.Contains(box) || !Boxes.Contains(box)) return;
        SetError(box, Check(box));
        Changed();
    }

    public void ShowSignIn() => Go(BdSignInStep.SignIn);
    public void ShowCreateAccount() => Go(BdSignInStep.CreateAccount);
    public void ShowForgot() => Go(BdSignInStep.Forgot);

    /// <summary>The main button.</summary>
    public Task SubmitAsync()
    {
        if (Busy) return Task.CompletedTask;
        Problem = Notice = null;
        if (!CheckAll())
        {
            Changed();
            return Task.CompletedTask;
        }

        var email = Value(BdSignInBox.Email).Trim();
        var password = Value(BdSignInBox.Password);
        return Step switch
        {
            BdSignInStep.SignIn => AttemptAsync(async () =>
            {
                var answer = await _backend.SignInAsync(email, password);
                if (answer.Session is { } session) Finish(session);
                else GoToCode(answer.ConfirmEmail!, Purpose.Verify, email);
            }),
            BdSignInStep.CreateAccount => AttemptAsync(async () =>
                GoToCode(
                    await _backend.StartSignUpAsync(
                        email, password, CleanName(BdSignInBox.FirstName), CleanName(BdSignInBox.LastName)),
                    Purpose.SignUp,
                    email)),
            BdSignInStep.Forgot => AttemptAsync(async () =>
                GoToCode(await _backend.StartResetAsync(email), Purpose.Reset, email)),
            _ => AttemptAsync(async () =>
                Finish(await _backend.VerifyAsync(
                    _sent!.PendingId,
                    Value(BdSignInBox.Code),
                    _purpose == Purpose.Reset ? Value(BdSignInBox.NewPassword) : null))),
        };
    }

    /// <summary>"Send a new code", on the code step.</summary>
    public Task ResendAsync()
    {
        if (Step != BdSignInStep.Code) return Task.CompletedTask;
        return AttemptAsync(async () =>
        {
            var password = Value(BdSignInBox.Password);
            switch (_purpose)
            {
                case Purpose.SignUp:
                    _sent = await _backend.StartSignUpAsync(
                        _codeEmail, password, CleanName(BdSignInBox.FirstName), CleanName(BdSignInBox.LastName));
                    break;
                case Purpose.Reset:
                    _sent = await _backend.StartResetAsync(_codeEmail);
                    break;
                default:
                    var answer = await _backend.SignInAsync(_codeEmail, password);
                    if (answer.Session is { } session)
                    {
                        Finish(session);
                        return;
                    }

                    _sent = answer.ConfirmEmail;
                    break;
            }

            _values.Remove(BdSignInBox.Code);
            _errors.Remove(BdSignInBox.Code);
            Notice = Strings.CodeResent;
        });
    }

    /// <summary>"Continue with …": the browser, and back.</summary>
    public Task ContinueWithAsync(BdOAuthProvider provider)
    {
        if (Busy) return Task.CompletedTask;
        return AttemptAsync(async () =>
        {
            using var wait = _browserWait = new CancellationTokenSource();
            Changed();
            try
            {
                var session = await BdSignInOAuth.SignInAsync(_backend, provider, Strings, _openBrowser, wait.Token);
                if (session is not null) Finish(session);
            }
            catch (OperationCanceledException) when (wait.IsCancellationRequested)
            {
                // They pressed Cancel.
            }
            finally
            {
                _browserWait = null;
            }
        });
    }

    /// <summary>Gives up on the sign-in open in the browser. Call it when the screen closes, too.</summary>
    public void CancelBrowser() => _browserWait?.Cancel();

    private void Finish(BdSignInSession session)
    {
        // The passwords have done their job.
        _values.Remove(BdSignInBox.Password);
        _values.Remove(BdSignInBox.NewPassword);
        _values.Remove(BdSignInBox.Code);
        SignedIn?.Invoke(this, session);
    }

    private async Task AttemptAsync(Func<Task> work)
    {
        if (Busy) return;
        Busy = true;
        Problem = Notice = null;
        Changed();
        try
        {
            await work();
        }
        catch (BdSignInException error)
        {
            // An answer about one box shows under it.
            if (BdSignInChecks.BoxFor(error.Code, Boxes) is { } box) SetError(box, error.Message);
            else Problem = error.Message;
        }
        finally
        {
            Busy = false;
            Changed();
        }
    }

    private void GoToCode(BdCodeSent sent, Purpose purpose, string email)
    {
        _sent = sent;
        _purpose = purpose;
        _codeEmail = email;
        Go(BdSignInStep.Code);
    }

    private void Go(BdSignInStep step)
    {
        Problem = Notice = null;
        _errors.Clear();
        _edited.Clear();
        _values.Remove(BdSignInBox.Code);
        _values.Remove(BdSignInBox.NewPassword);
        Step = step;
        Changed();
    }

    private string? CleanName(BdSignInBox box) => Value(box).Trim() is { Length: > 0 } name ? name : null;

    private string? Check(BdSignInBox box) =>
        BdSignInChecks.Problem(box, Value(box), newPassword: Step == BdSignInStep.CreateAccount, Strings);

    private bool CheckAll()
    {
        foreach (var box in Boxes) SetError(box, Check(box));
        foreach (var box in Boxes)
        {
            if (!_errors.ContainsKey(box)) continue;
            FocusRequested?.Invoke(this, box);
            return false;
        }

        return true;
    }

    private void SetError(BdSignInBox box, string? message)
    {
        if (message is null) _errors.Remove(box);
        else _errors[box] = message;
    }

    private void Changed() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(""));
}
