namespace BusinessDash.Forms;

/// <summary>This device's clock (epoch ms) and how often a quiz looks at it. A test brings its own.</summary>
internal sealed record BdQuizTiming(Func<double> Now, TimeSpan Tick, TimeSpan DraftDelay)
{
    internal static BdQuizTiming Real { get; } = new(
        () => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), TimeSpan.FromMilliseconds(500), TimeSpan.FromMilliseconds(750));
}

/// <summary>
/// A quiz being taken: the pure engine plus its async parts (BD calls, the
/// clock, autosave). The WPF <c>BdQuiz</c> draws one; a custom UI can listen to
/// <see cref="Changed"/>, draw <see cref="Screen"/> and call the same methods.
/// </summary>
/// <remarks>
/// Call it from one thread, as a UI does. The clock and autosave come back to
/// the thread it was made on. Dispose it when the quiz goes away.
/// </remarks>
public sealed class BdQuizController : IDisposable
{
    private readonly BdQuizOptions _options;
    private readonly BdQuizBackend? _backend;
    private readonly BdQuizTiming _timing;
    private readonly CancellationTokenSource _closed = new();
    private CancellationTokenSource? _ticker;
    private CancellationTokenSource? _draft;
    private IReadOnlyDictionary<string, BdJson> _lastDraft;

    private bool _resting;

    /// <summary>Goes up on a retake: replies to an earlier run are dropped.</summary>
    private int _run;

    /// <param name="backend">
    /// BD's side (<see cref="BdQuizzes.InvitationBackend"/> or
    /// <see cref="BdQuizzes.PracticeBackend"/>). Null for a local run, graded here.
    /// </param>
    /// <param name="initial">Where a resumed quiz was left (<see cref="BdQuizInvitation.Initial"/>).</param>
    public BdQuizController(BdQuizOptions options, BdQuizBackend? backend = null, BdQuizInitial? initial = null)
        : this(options, backend, initial, BdQuizTiming.Real)
    {
    }

    internal BdQuizController(BdQuizOptions options, BdQuizBackend? backend, BdQuizInitial? initial, BdQuizTiming timing)
    {
        var local = options.Local ?? backend is null;
        _options = options with { Local = local, CanRestart = options.CanRestart ?? local };
        _backend = backend;
        _timing = timing;
        Config = new BdQuizConfig(_options, options.Seed ?? BdQuizArrange.RandomSeed());
        State = BdQuizEngine.InitialState(Config, initial, timing.Now());
        Screen = BdQuizScreen.Of(Config, State, timing.Now());
        _lastDraft = State.Answers;
        SyncClock();
    }

    public BdQuizConfig Config { get; private set; }
    public BdQuizState State { get; private set; }

    /// <summary>Exactly what the quiz screen shows now.</summary>
    public BdQuizScreen Screen { get; private set; }

    /// <summary><see cref="Screen"/> is a new one. While a timer runs that's twice a second.</summary>
    public event EventHandler? Changed;

    /// <summary>Raised once, when the quiz ends (scored, submitted, or timed out).</summary>
    public event EventHandler<BdQuizCompletion>? Done;

    // Taking the quiz

    public void SetAnswer(string fieldId, BdJson value) => Answer(BdQuizEngine.SetAnswer(Config, State, fieldId, value));

    public void ChooseDontKnow(string fieldId) => Answer(BdQuizEngine.ChooseDontKnow(Config, State, fieldId));

    /// <summary>Pick or unpick a lettered choice: one answer, or toggled in a multi-select's list.</summary>
    public void Choose(string fieldId, string label)
    {
        if (Config.Question(fieldId) is not { } field) return;
        if (!BdQuizArrange.IsMultiSelect(field))
        {
            SetAnswer(fieldId, label);
            return;
        }

        var picked = State.Answers.GetValueOrDefault(fieldId)?.ArrayValue ?? [];
        BdJson choice = label;
        SetAnswer(fieldId, BdJson.List(picked.Contains(choice) ? picked.Where(item => item != choice) : picked.Append(choice)));
    }

    private void Answer(BdQuizState next)
    {
        if (ReferenceEquals(next, State)) return;
        Set(next);
        _ = SaveDraftSoonAsync();
    }

    /// <summary>
    /// Run a screen action (<see cref="BdQuizAction.Id"/>). Never throws: a
    /// problem shows on the screen. <see cref="BdQuizActionId.SignIn"/> is the host's.
    /// </summary>
    public Task PerformAsync(BdQuizActionId action)
    {
        switch (action)
        {
            case BdQuizActionId.Start: return StartAsync();
            case BdQuizActionId.Back:
                Set(BdQuizEngine.Back(Config, State));
                return Task.CompletedTask;
            case BdQuizActionId.Retake:
                Restart();
                return Task.CompletedTask;
            case BdQuizActionId.SignIn: return Task.CompletedTask;
            default: return AdvanceAsync();
        }
    }

    /// <summary>Start the clock (timed quizzes).</summary>
    public Task StartAsync()
    {
        if (State.StartedAt is not null || State.Pending is not null) return Task.CompletedTask;
        Set(State with { Pending = BdQuizPending.Start, Error = null });
        return AskAsync(Config.Words.StartFailed, async () =>
        {
            var info = _backend?.Start is { } start ? await start(_closed.Token) : BdQuizEngine.LocalStart(Config, _timing.Now());
            return state => BdQuizEngine.Started(state, info, _timing.Now());
        });
    }

    /// <summary>The main button: lock and check, next, or submit.</summary>
    public Task AdvanceAsync()
    {
        var step = BdQuizEngine.Advance(Config, State, _timing.Now());
        Set(step.State);
        if (step.Submit is { } answers) return SubmitAsync(answers, Config.Words.SubmitFailed);
        return step.Lock is { } answer ? LockAsync(answer.FieldId, answer.Answer) : Task.CompletedTask;
    }

    /// <summary>A fresh run (local quizzes): a new order when anything is shuffled.</summary>
    public void Restart()
    {
        if (!Config.Local) return;
        _run++;
        _draft?.Cancel();
        Config = new BdQuizConfig(_options, BdQuizArrange.RandomSeed());
        State = BdQuizEngine.InitialState(Config, null, _timing.Now());
        _lastDraft = State.Answers;
        SyncClock();
        Publish();
    }

    /// <summary>Read the clock again: move the timer, submit when time is up. Runs by itself while a timer does.</summary>
    internal async Task TickAsync()
    {
        if (!BdQuizEngine.DeadlinePassed(Config, State, _timing.Now()))
        {
            Publish();
            return;
        }

        var answers = State.Answers;
        Set(BdQuizEngine.TimeUp(State));
        if (Config.FeedbackMode == BdQuizFeedbackMode.End && _backend?.SaveDraft is { } save)
        {
            try
            {
                await save(answers, _closed.Token);
            }
            catch (Exception)
            {
                // The submission carries the answers anyway; the draft is a backstop.
            }
        }

        await SubmitAsync(answers, Config.Words.TimedSubmitFailed);
    }

    /// <summary>
    /// Nobody is looking: a clock that only counts up stops ticking (the time
    /// still counts). A countdown goes on, and submits when it runs out.
    /// </summary>
    internal bool Resting
    {
        get => _resting;
        set
        {
            _resting = value;
            SyncClock();
            if (!value) Publish();
        }
    }

    /// <summary>Stop the clock and autosave, and drop any reply still on its way.</summary>
    public void Dispose()
    {
        _run++;
        _ticker?.Cancel();
        _draft?.Cancel();
        _closed.Cancel();
    }

    // Internals

    private void Publish()
    {
        Screen = BdQuizScreen.Of(Config, State, _timing.Now());
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Set(BdQuizState next)
    {
        var finished = State.Completion is null ? next.Completion : null;
        State = next;
        SyncClock();
        Publish();
        if (finished is not null) Done?.Invoke(this, finished);
    }

    private void SyncClock()
    {
        var running = Config.TimerEnabled && State.StartedAt is not null && State.Completion is null && !_closed.IsCancellationRequested
            && !(_resting && State.DeadlineAt is null);
        if (running && _ticker is null)
        {
            _ticker = new CancellationTokenSource();
            _ = TickWhileRunningAsync(_ticker.Token);
        }
        else if (!running)
        {
            _ticker?.Cancel();
            _ticker = null;
        }
    }

    private async Task TickWhileRunningAsync(CancellationToken stop)
    {
        while (true)
        {
            await Task.Delay(_timing.Tick, stop).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
            if (stop.IsCancellationRequested) return;
            await TickAsync();
        }
    }

    private async Task SaveDraftSoonAsync()
    {
        if (_backend?.SaveDraft is not { } save || Config.FeedbackMode != BdQuizFeedbackMode.End) return;
        if (Config.TimerEnabled && State.StartedAt is null) return;
        _draft?.Cancel();
        var draft = _draft = CancellationTokenSource.CreateLinkedTokenSource(_closed.Token);
        try
        {
            await Task.Delay(_timing.DraftDelay, draft.Token);
            var answers = State.Answers;
            if (BdJson.SameFields(answers, _lastDraft)) return;
            _lastDraft = answers;
            await save(answers, draft.Token);
        }
        catch (OperationCanceledException)
        {
            // Another answer came, or the quiz ended.
        }
        catch (Exception error) when (!draft.IsCancellationRequested)
        {
            Set(State with { Error = Words(error, Config.Words.DraftFailed) });
        }
        catch (Exception)
        {
            // A draft nobody is waiting for any more.
        }
    }

    /// <summary>
    /// One question to BD (or the local grader), and the state its answer makes.
    /// An answer to an earlier run, or to a quiz that closed, is dropped.
    /// </summary>
    private async Task AskAsync(string failure, Func<Task<Func<BdQuizState, BdQuizState>>> ask)
    {
        var run = _run;
        Func<BdQuizState, BdQuizState> next;
        try
        {
            next = await ask();
        }
        catch (Exception error)
        {
            var message = Words(error, failure);
            next = state => BdQuizEngine.Failed(state, message);
        }

        if (run == _run) Set(next(State));
    }

    private Task SubmitAsync(IReadOnlyDictionary<string, BdJson> answers, string failure)
    {
        _draft?.Cancel();
        return AskAsync(failure, async () =>
        {
            if (_backend is null)
            {
                return state => BdQuizEngine.Completed(state, BdQuizEngine.LocalCompletion(Config, state, answers, _timing.Now()));
            }

            var graded = await _backend.Submit(answers, Config.Questions.Select(field => field.Id).ToList(), _closed.Token);
            return state =>
            {
                if (!Config.Local) return BdQuizEngine.Completed(state, graded);
                // Graded by BD but timed here (a practice run): add the timing.
                var (timedOut, seconds) = BdQuizEngine.LocalTiming(state, _timing.Now());
                return BdQuizEngine.Completed(state, graded with
                {
                    TimedOut = graded.TimedOut ?? timedOut,
                    DurationSeconds = graded.DurationSeconds ?? seconds,
                });
            };
        });
    }

    private Task LockAsync(string fieldId, BdJson answer) => AskAsync(Config.Words.LockFailed, async () =>
    {
        var result = _backend is null
            ? BdQuizEngine.LocalResult(Config, fieldId, answer)
            : _backend.LockAnswer is { } grade ? await grade(fieldId, answer, _closed.Token) : null;
        return state => result is null
            ? BdQuizEngine.Failed(state, Config.Words.Unscorable)
            : BdQuizEngine.Locked(Config, state, fieldId, answer, result, _timing.Now());
    });

    /// <summary>BD's own words when it sent some (not a lost connection); otherwise the quiz's.</summary>
    private static string Words(Exception error, string fallback) =>
        error is BdFormsException { Status: not 0, Message.Length: > 0 } ? error.Message : fallback;
}
