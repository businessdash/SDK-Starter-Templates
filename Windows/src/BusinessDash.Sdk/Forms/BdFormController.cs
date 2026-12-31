namespace BusinessDash.Forms;

/// <summary>
/// The headless form: state and behaviour, no UI.
/// </summary>
/// <remarks>
/// <para>
/// The WPF <c>BdForm</c> draws one of these, and an app that wants its own UI
/// can drive it directly: values, errors, steps and submission, with BD's
/// rules applied exactly as the server applies them.
/// </para>
/// <code>
/// var form = new BdFormController("contact", new BdPackageFormsBackend(client));
/// form.Changed += (_, _) => Draw(form.State);
/// await form.LoadAsync();
/// form.SetValue("email", "ada@example.com");
/// var result = await form.SubmitAsync();
/// </code>
/// <para>
/// Call it from one thread, as a UI does. After an await it comes back to the
/// thread it was called on, so <see cref="Changed"/> is raised there too.
/// </para>
/// </remarks>
public sealed class BdFormController
{
    private readonly IBdFormsBackend? _backend;
    private readonly CancellationToken _lifetime;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, BdPickedFile> _pendingFiles = [];
    private IReadOnlyDictionary<string, BdJson> _seed = new Dictionary<string, BdJson>();
    private IReadOnlyDictionary<string, BdBusinessFunction> _functions = new Dictionary<string, BdBusinessFunction>();
    private IReadOnlyDictionary<string, BdFormula.UserFunction> _userFunctions = new Dictionary<string, BdFormula.UserFunction>();
    private IReadOnlyList<BdFormField> _calculations = [];
    private IReadOnlyDictionary<string, BdFormField> _fields = new Dictionary<string, BdFormField>();

    /// <param name="form">The form's slug.</param>
    /// <param name="lifetime">Stops the loading the form starts by itself, when its screen closes.</param>
    public BdFormController(string form, IBdFormsBackend backend, CancellationToken lifetime = default)
    {
        Form = form;
        _backend = backend;
        _lifetime = lifetime;
    }

    /// <summary>A form you already have (bundled, or built in code). Pass a backend to be able to submit it.</summary>
    public BdFormController(BdFormSchema schema, IBdFormsBackend? backend = null, CancellationToken lifetime = default)
    {
        Form = schema.Slug;
        _backend = backend;
        _lifetime = lifetime;
        Adopt(schema);
    }

    public string Form { get; }
    public BdFormState State { get; private set; } = new();
    public BdSubmitOptions SubmitOptions { get; set; } = new();

    /// <summary><see cref="State"/> is a new snapshot.</summary>
    public event EventHandler? Changed;

    public event EventHandler<BdSubmitSuccess>? Succeeded;
    public event EventHandler<BdSubmitFailure>? Failed;

    /// <summary>
    /// Collects a card for a <c>credit_card</c> field. BD creates the Stripe
    /// intent on the business's connected account; your handler shows Stripe's
    /// own page with it and returns the confirmed intent id. Card details never
    /// pass through this package or BD.
    /// </summary>
    public Func<BdPaymentIntent, BdFormField, CancellationToken, Task<string>>? PaymentHandler { get; set; }

    /// <summary>What a visitor reads for a problem: (reason, label, field). Replace to localize or reword.</summary>
    public Func<string, string, BdFormField?, string> Messages { get; set; } = BdFormMessages.Message;

    private void Update(Func<BdFormState, BdFormState> change)
    {
        lock (_gate)
        {
            var next = change(State);
            if (ReferenceEquals(next, State)) return;
            State = next;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Fetch the form. Safe to call again (a retry after a failure).</summary>
    public async Task LoadAsync(CancellationToken cancel = default)
    {
        if (State.Status is BdLoadStatus.Ready or BdLoadStatus.Loading || _backend is null) return;
        Update(state => state with { Status = BdLoadStatus.Loading, LoadError = null });
        try
        {
            Adopt(await _backend.SchemaAsync(Form, cancel));
        }
        catch (OperationCanceledException)
        {
            Update(state => state with { Status = BdLoadStatus.Idle });
            throw;
        }
        catch (Exception error)
        {
            var why = error is BdException ? error.Message : "Couldn't load the form.";
            Update(state => state with { Status = BdLoadStatus.Failed, LoadError = why });
        }
    }

    private void Adopt(BdFormSchema schema)
    {
        _fields = BdFormRules.FieldsById(schema.Fields);
        // The first definition wins on a duplicate, as on the other platforms.
        _functions = schema.BusinessFunctions.DistinctBy(function => function.Id).ToDictionary(function => function.Id);
        _userFunctions = BdFormula.UserFunctions(schema.BusinessFunctions
            .DistinctBy(function => BdJS.Upper(function.Slug))
            .Select(function => KeyValuePair.Create(BdJS.Upper(function.Slug), function)));
        _calculations = _fields.Values.Where(field => field.Type == "calculation").ToList();
        _seed = Calculated(BdFormRules.SeedInitialData(schema.Fields));
        _pendingFiles.Clear();
        Update(state => state with
        {
            Status = BdLoadStatus.Ready,
            LoadError = null,
            Schema = schema,
            Values = _seed,
            Errors = new Dictionary<string, string>(),
            Step = 0,
            Result = null,
            HasAttempted = false,
        });
        // Conditions that compare a collection record's column need the
        // records loaded before they can evaluate.
        foreach (var rule in _fields.Values.Select(field => field.ConditionRule))
        {
            if (rule is { MatchField: not null, FieldId: { } source }) _ = LoadCollectionOptionsAsync(source, _lifetime);
        }
    }

    // Schema

    public IReadOnlyList<BdFormField> Fields => State.Schema?.Fields ?? [];
    public BdFormSettings Settings => State.Schema?.Settings ?? new BdFormSettings();
    public BdFormField? Field(string id) => _fields.GetValueOrDefault(id);
    public bool IsConsecutive => Settings.IsConsecutive == true;

    /// <summary>
    /// The steps the visitor will walk: one holding everything, or one per
    /// visible top-level element. Worked out again as answers change, because a
    /// condition can add or remove a page.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<BdFormField>> Steps => BdFormRules.ComputeSteps(Fields, IsConsecutive, Resolver());

    public int StepCount => Math.Max(Steps.Count, 1);
    public int CurrentStep => Math.Clamp(State.Step, 0, StepCount - 1);
    public IReadOnlyList<BdFormField> VisibleFields => Steps.ElementAtOrDefault(CurrentStep) ?? [];
    public bool IsFirstStep => CurrentStep == 0;
    public bool IsLastStep => CurrentStep == StepCount - 1;

    public string StepTitle(int index)
    {
        var field = Steps.ElementAtOrDefault(index)?.FirstOrDefault();
        return field?.StepTitle ?? (field?.Label is { Length: > 0 } label ? label : $"Step {index + 1}");
    }

    public bool CanSubmit => Problems(Fields).Count == 0;
    public bool IsSubmitted => State.Result?.IsSuccess == true;

    /// <summary>Anything changed since the form loaded (for an exit confirmation).</summary>
    public bool IsDirty => !BdJson.SameFields(State.Values, _seed);

    // Values

    public BdJson? Value(BdFieldPath path) => Scope(path.Entries).GetValueOrDefault(path.FieldId);

    public void SetValue(BdFieldPath path, BdJson? value)
    {
        Update(state => state with { Values = Calculated(Write(state.Values, path.Entries, path.FieldId, value)) });
        Revalidate(path);
    }

    /// <summary>The values a field inside these repeater entries sees.</summary>
    public IReadOnlyDictionary<string, BdJson> Scope(IReadOnlyList<BdFieldPath.Entry> entries)
    {
        var scope = State.Values;
        foreach (var entry in entries)
        {
            scope = scope.GetValueOrDefault(entry.RepeaterId)?.ArrayValue?.ElementAtOrDefault(entry.Index)?.ObjectValue
                ?? new Dictionary<string, BdJson>();
        }

        return scope;
    }

    private static OrderedDictionary<string, BdJson> Write(
        IReadOnlyDictionary<string, BdJson> scope, IReadOnlyList<BdFieldPath.Entry> entries, string id, BdJson? value)
    {
        var next = new OrderedDictionary<string, BdJson>(scope);
        if (entries.Count == 0)
        {
            next[id] = value ?? BdJson.Null;
            return next;
        }

        var (repeater, index) = entries[0];
        var list = (scope.GetValueOrDefault(repeater)?.ArrayValue ?? []).ToList();
        while (list.Count <= index) list.Add(BdJson.EmptyObject);
        var inner = list[index].ObjectValue ?? new Dictionary<string, BdJson>();
        list[index] = new BdJson.Obj(Write(inner, entries.Skip(1).ToList(), id, value));
        next[repeater] = new BdJson.Arr(list);
        return next;
    }

    private IReadOnlyDictionary<string, BdJson> Calculated(IReadOnlyDictionary<string, BdJson> values)
    {
        if (_calculations.Count == 0) return values;
        var next = new OrderedDictionary<string, BdJson>(values);
        IReadOnlyDictionary<string, BdJson> current = next;
        foreach (var field in _calculations)
        {
            if (field.CalculationConfig is not { } config) continue;
            var outcome = BdCalculation.Compute(config, id => current.GetValueOrDefault(id), _functions, _userFunctions);
            next[field.Id] = outcome.Ok && outcome.Value is { } value ? value : BdJson.Null;
        }

        return next;
    }

    // Repeaters

    /// <summary>A repeater's entries. There is always one to fill in.</summary>
    public IReadOnlyList<BdJson> Entries(BdFieldPath repeater) =>
        Value(repeater)?.ArrayValue is { Count: > 0 } list
            ? list.Select(entry => entry as BdJson.Obj ?? BdJson.EmptyObject).ToList()
            : [BdJson.EmptyObject];

    public bool CanAddEntry(BdFieldPath repeater) =>
        Field(repeater.FieldId) is { } field && Entries(repeater).Count < (field.PopulatorConfig?.MaxInstances ?? 10);

    public void AddEntry(BdFieldPath repeater)
    {
        if (CanAddEntry(repeater)) SetValue(repeater, BdJson.List([.. Entries(repeater), BdJson.EmptyObject]));
    }

    public void RemoveEntry(BdFieldPath repeater, int index)
    {
        var list = Entries(repeater).ToList();
        if (index < 0 || index >= list.Count || list.Count <= 1) return;
        list.RemoveAt(index);
        // Errors are keyed by entry index; shifting entries invalidates them.
        var prefix = repeater.Key + "[";
        Update(state => state with { Errors = Without(state.Errors, key => key.StartsWith(prefix, StringComparison.Ordinal)) });
        SetValue(repeater, new BdJson.Arr(list));
    }

    // Conditions

    /// <summary>Resolves the value a condition compares, inside the given entries.</summary>
    public Func<BdConditionRule, BdJson?> Resolver(IReadOnlyList<BdFieldPath.Entry>? entries = null) => BdFormRules.Resolver(
        entries is { Count: > 0 }
            ? Scope(entries)
            : BdFormRules.WithDerivedFieldValues(Fields, BdFormRules.DeriveReferenceValues(Fields, State.Values)),
        ResolveMatch);

    /// <summary>Is this block or page showing right now?</summary>
    public bool IsVisible(BdFormField node, IReadOnlyList<BdFieldPath.Entry>? entries = null) =>
        BdFormRules.IsNodeVisible(node, Resolver(entries));

    /// <summary>Children of a concurrent-reveal group shown so far.</summary>
    public int RevealCount(BdFormField group, IReadOnlyList<BdFieldPath.Entry>? entries = null)
    {
        var children = group.Children ?? [];
        return group.ConcurrentReveal == true ? BdFormRules.ConcurrentRevealCount(children, Scope(entries ?? [])) : children.Count;
    }

    /// <summary>A chosen record's column in place of its id, once the records are loaded.</summary>
    private BdJson? ResolveMatch(BdConditionRule rule, BdJson? stored)
    {
        if (stored is null || rule.MatchField is not { } column
            || State.CollectionOptions.GetValueOrDefault(rule.FieldId ?? "") is not { Status: BdLoadStatus.Ready } loaded)
        {
            return stored;
        }

        BdJson One(BdJson id)
        {
            var record = loaded.Items.FirstOrDefault(option => option.Value == BdJS.String(id));
            if (record is null) return id;
            return column == "__label__" ? record.Label : record.Match?.GetValueOrDefault(column) is { } cell ? cell : id;
        }

        return stored.ArrayValue is { } list ? string.Join(", ", list.Select(id => BdJS.String(One(id)))) : One(stored);
    }

    // Validation

    public string? Error(BdFieldPath path) => State.Errors.GetValueOrDefault(path.Key);

    /// <summary>Required and value problems within these nodes, keyed by path.</summary>
    private OrderedDictionary<string, string> Problems(IReadOnlyList<BdFormField> nodes)
    {
        var found = new OrderedDictionary<string, string>();
        foreach (var missing in BdFormRules.FindMissingRequired(nodes, State.Values, ResolveMatch))
        {
            found[missing.Path] = Messages("required", missing.Label, Field(missing.Id));
        }

        foreach (var bad in BdFormRules.FindInvalidValues(nodes, State.Values, ResolveMatch))
        {
            found.TryAdd(bad.Path, Messages(bad.Reason, bad.Label, Field(bad.Id)));
        }

        return found;
    }

    /// <summary>
    /// Check one field now (call when it loses focus). Shows a format problem
    /// right away; a missing answer only once the visitor has tried to move on.
    /// </summary>
    public void Validate(BdFieldPath path)
    {
        if (Field(path.FieldId) is not { } field) return;
        var value = Value(path);
        var reason = BdFormRules.IsPendingUpload(value)
            ? null
            : BdFormRules.ValidateValue(field, value) ?? BdFormRules.ClientOnlyRule(field, value);
        var missing = State.HasAttempted
            && (field.Required || field.MustBeTrue == true)
            && !BdFieldType.IsStaticOrLayout(field.Type)
            && BdFormRules.IsEmpty(field, value);
        SetError(path.Key, reason is null && !missing ? null : Messages(reason ?? "required", field.Label, field));
    }

    private static OrderedDictionary<string, string> Without(IReadOnlyDictionary<string, string> errors, Func<string, bool> drop) =>
        new(errors.Where(pair => !drop(pair.Key)));

    private void SetError(string key, string? message) => Update(state =>
    {
        if (state.Errors.GetValueOrDefault(key) == message) return state;
        var next = Without(state.Errors, _ => false);
        if (message is null) next.Remove(key);
        else next[key] = message;
        return state with { Errors = next };
    });

    /// <summary>After an edit: clear a fixed error, refresh one still wrong, and keep either/or and repeater errors in step.</summary>
    private void Revalidate(BdFieldPath path)
    {
        if (State.Errors.ContainsKey(path.Key)) Validate(path);
        // An either/or or repeater error clears once its requirement is met.
        if (!State.HasAttempted || State.Errors.Count == 0) return;
        var current = Problems(Fields);
        bool Met(string key) => !current.ContainsKey(key)
            && Field(key[(key.LastIndexOf('.') + 1)..])?.Type is "or_condition" or "multi_populator";
        if (State.Errors.Keys.Any(Met)) Update(state => state with { Errors = Without(state.Errors, Met) });
    }

    // Steps

    /// <summary>Advance if the current step is complete; otherwise show what's missing.</summary>
    public bool Next()
    {
        var steps = Steps;
        var index = CurrentStep;
        if (index >= steps.Count - 1) return false;
        var found = Problems(steps[index]);
        Update(state => state with
        {
            HasAttempted = true,
            Errors = found,
            Step = found.Count == 0 ? index + 1 : index,
            ErrorAttempts = state.ErrorAttempts + (found.Count == 0 ? 0 : 1),
        });
        return found.Count == 0;
    }

    public void Back()
    {
        var index = CurrentStep;
        if (index > 0) Update(state => state with { Step = index - 1, Errors = new Dictionary<string, string>() });
    }

    // Files

    /// <summary>
    /// Add picked files to a <c>file_upload</c> field. Files the field doesn't
    /// accept are refused with a message; the rest upload on submit.
    /// </summary>
    public void AddFiles(BdFieldPath path, IEnumerable<BdPickedFile> files)
    {
        if (Field(path.FieldId) is not { } field) return;
        var list = (Value(path)?.ArrayValue ?? []).ToList();
        string? problem = null;
        foreach (var file in files)
        {
            if (list.Count >= (field.FileConfig?.MaxFiles ?? 1))
            {
                problem = Messages("max", field.Label, field);
                break;
            }

            if (BdFormRules.FileProblem(file.Name, file.MimeType, file.Size, field.FileConfig?.AllowedTypes, field.FileConfig?.MaxSize) is { } refused)
            {
                problem = refused;
                continue;
            }

            list.Add(Placeholder(file, field.Id));
        }

        SetValue(path, new BdJson.Arr(list));
        if (problem is not null) SetError(path.Key, problem);
    }

    /// <summary>
    /// Why a file can't be added, shown on the field, or null when it can.
    /// Ask before reading a file into memory: a video can be bigger than it.
    /// </summary>
    internal string? Refusal(BdFieldPath path, string name, string mimeType, long size)
    {
        if (Field(path.FieldId) is not { } field) return null;
        var refused = field.Type == "image_input"
            ? BdFormRules.FileProblem(name, mimeType, size, field.ImageInputConfig?.AllowedTypes ?? ["image/*"], field.ImageInputConfig?.MaxSize ?? 5)
            : BdFormRules.FileProblem(name, mimeType, size, field.FileConfig?.AllowedTypes, field.FileConfig?.MaxSize);
        // An array holds 2 GB at most, whatever the form allows.
        refused ??= size > Array.MaxLength ? $"\"{name}\" is too big to send." : null;
        if (refused is not null) SetError(path.Key, refused);
        return refused;
    }

    /// <summary>Something went wrong with a field outside the form's rules, such as a file that can't be read.</summary>
    internal void Problem(BdFieldPath path, string message) => SetError(path.Key, message);

    public void RemoveFile(BdFieldPath path, int index)
    {
        var list = (Value(path)?.ArrayValue ?? []).ToList();
        if (index < 0 || index >= list.Count) return;
        if (list[index]["localId"]?.StringValue is { } id) _pendingFiles.Remove(id);
        list.RemoveAt(index);
        SetValue(path, new BdJson.Arr(list));
    }

    /// <summary>Set an <c>image_input</c> from a picked image; it uploads on submit.</summary>
    public void SetImage(BdFieldPath path, BdPickedFile file)
    {
        if (Field(path.FieldId) is not { } field) return;
        var config = field.ImageInputConfig;
        var refused = BdFormRules.FileProblem(
            file.Name, file.MimeType, file.Size, config?.AllowedTypes ?? ["image/*"], config?.MaxSize ?? 5);
        if (refused is not null) SetError(path.Key, refused);
        else SetValue(path, Placeholder(file, field.Id));
    }

    /// <summary>The bytes behind a picked file that hasn't been sent yet, for a preview.</summary>
    public BdPickedFile? PendingFile(BdJson? value) =>
        value?["localId"]?.StringValue is { } id ? _pendingFiles.GetValueOrDefault(id) : null;

    private BdJson Placeholder(BdPickedFile file, string fieldId)
    {
        var id = Guid.NewGuid().ToString();
        _pendingFiles[id] = file;
        return BdJson.Object(
            ("pending", true), ("localId", id), ("fieldId", fieldId),
            ("name", file.Name), ("size", file.Size), ("mimeType", file.MimeType));
    }

    // Remote data

    private static Dictionary<string, BdLoadState<T>> With<T>(
        IReadOnlyDictionary<string, BdLoadState<T>> all, string id, BdLoadState<T>? state)
    {
        var next = new Dictionary<string, BdLoadState<T>>(all);
        if (state is null) next.Remove(id);
        else next[id] = state;
        return next;
    }

    private void SetOptions(string fieldId, BdLoadState<BdCollectionOption>? options) =>
        Update(state => state with { CollectionOptions = With(state.CollectionOptions, fieldId, options) });

    private void SetSlots(string fieldId, BdLoadState<string>? slots) =>
        Update(state => state with { ScheduleSlots = With(state.ScheduleSlots, fieldId, slots) });

    /// <summary>Fetch a <c>collection_select</c>'s records, once. Call it again to retry a failure.</summary>
    public Task LoadCollectionOptionsAsync(string fieldId, CancellationToken cancel = default) =>
        State.CollectionOptions.GetValueOrDefault(fieldId)?.Status is BdLoadStatus.Ready or BdLoadStatus.Loading
            ? Task.CompletedTask
            : FetchAsync(
                state => SetOptions(fieldId, state),
                backend => backend.CollectionOptionsAsync(Form, fieldId, cancel),
                "Couldn't load the options.");

    /// <summary>Open booking times for an auto-schedule field, three weeks ahead.</summary>
    public Task LoadScheduleSlotsAsync(string fieldId, bool reload = false, CancellationToken cancel = default)
    {
        var status = State.ScheduleSlots.GetValueOrDefault(fieldId)?.Status;
        if (status == BdLoadStatus.Loading || (status == BdLoadStatus.Ready && !reload)) return Task.CompletedTask;
        var now = DateTimeOffset.UtcNow;
        return FetchAsync(
            state => SetSlots(fieldId, state),
            backend => backend.ScheduleSlotsAsync(Form, fieldId, now, now.AddDays(21), cancel),
            "Couldn't load open times.");
    }

    /// <summary>A load the visitor waits for. Its failure is something to show, never an exception.</summary>
    private async Task FetchAsync<T>(
        Action<BdLoadState<T>?> set, Func<IBdFormsBackend, Task<IReadOnlyList<T>>> fetch, string failure)
    {
        if (_backend is null)
        {
            set(BdLoadState<T>.Failed(failure));
            return;
        }

        set(BdLoadState<T>.Loading);
        try
        {
            set(BdLoadState<T>.Ready(await fetch(_backend)));
        }
        catch (OperationCanceledException)
        {
            set(null);
        }
        catch (Exception)
        {
            set(BdLoadState<T>.Failed(failure));
        }
    }

    /// <summary>Run the app's payment handler for a <c>credit_card</c> field.</summary>
    public async Task CollectPaymentAsync(BdFieldPath path, CancellationToken cancel = default)
    {
        if (Field(path.FieldId) is not { } field) return;
        if (_backend is null || PaymentHandler is null)
        {
            SetError(path.Key, "Card entry isn't set up in this app.");
            return;
        }

        try
        {
            var intent = await _backend.PaymentIntentAsync(Form, field.Id, cancel);
            SetValue(path, await PaymentHandler(intent, field, cancel));
            SetError(path.Key, null);
        }
        catch (OperationCanceledException)
        {
            // The visitor closed the card page.
        }
        catch (Exception error)
        {
            SetError(path.Key, string.IsNullOrWhiteSpace(error.Message) ? "The card couldn't be saved." : error.Message);
        }
    }

    // Submit

    /// <summary>
    /// Validate everything, upload picked files, and submit. Never throws for a
    /// failed submission: every outcome, including no connection, comes back as
    /// a result, and field-level problems land in the state's errors. A second
    /// call while one is running does nothing and returns null.
    /// </summary>
    public async Task<BdSubmitResult?> SubmitAsync(CancellationToken cancel = default)
    {
        if (State.IsSubmitting) return null;
        Update(state => state with { HasAttempted = true });
        var found = Problems(Fields);
        if (found.Count > 0)
        {
            return Refuse(
                BdSubmitFailureReason.ClientValidationFailed,
                $"Please fix the highlighted field{(found.Count == 1 ? "" : "s")}.",
                found);
        }

        // Form-wide file cap across every file field.
        var attached = _fields.Values
            .Where(field => field.Type == "file_upload")
            .Select(field => (field.Id, Count: State.Values.GetValueOrDefault(field.Id)?.ArrayValue?.Count ?? 0))
            .Where(field => field.Count > 0)
            .ToList();
        if (attached.Sum(field => field.Count) > BdFormRules.FormWideMaxFiles)
        {
            return Refuse(
                BdSubmitFailureReason.ClientValidationFailed,
                $"Please attach at most {BdFormRules.FormWideMaxFiles} files in total.",
                attached.ToDictionary(field => field.Id, _ => $"At most {BdFormRules.FormWideMaxFiles} files in total."));
        }

        if (_backend is null)
        {
            return Refuse(BdSubmitFailureReason.NetworkError, "This form has nowhere to submit to.", new Dictionary<string, string>());
        }

        Update(state => state with { Errors = new Dictionary<string, string>(), IsSubmitting = true });
        try
        {
            // Upload every picked file, swapping placeholders for stored files.
            var uploadErrors = new OrderedDictionary<string, string>();
            var values = await UploadedAsync(State.Values, "", _backend, uploadErrors, cancel);
            Update(state => state with { Values = values });
            if (uploadErrors.Count > 0)
            {
                return Refuse(
                    BdSubmitFailureReason.NetworkError, "Some files couldn't be uploaded. Please try again.", uploadErrors);
            }

            var options = SubmitOptions;
            var submission = new BdSubmission(
                BdFormRules.ToSubmissionPayload(Fields, values),
                options.SubmitterEmail,
                options.SubmitterName,
                options.DryRun ? true : null,
                options.Source,
                options.Referrer,
                options.Metadata);
            var result = await _backend.SubmitAsync(Form, submission, cancel);
            if (result is BdSubmitFailure failure)
            {
                ShowFailure(failure, FieldErrors(failure.Issues));
            }
            else
            {
                Update(state => state with { Result = result });
                Succeeded?.Invoke(this, (BdSubmitSuccess)result);
            }

            return result;
        }
        catch (BdException error)
        {
            // A backend of the app's own that throws where it should answer.
            return Refuse(BdSubmitFailureReason.NetworkError, error.Message, new Dictionary<string, string>());
        }
        finally
        {
            Update(state => state with { IsSubmitting = false });
        }
    }

    private BdSubmitFailure Refuse(BdSubmitFailureReason reason, string message, IReadOnlyDictionary<string, string> errors)
    {
        var kind = reason == BdSubmitFailureReason.ClientValidationFailed ? "invalid" : "upload";
        var issues = errors.Select(pair =>
        {
            var id = pair.Key[(pair.Key.LastIndexOf('.') + 1)..];
            return new BdFormIssue(id, Field(id)?.Label ?? id, kind, pair.Value);
        }).ToList();
        var failure = new BdSubmitFailure(0, reason, message, issues);
        ShowFailure(failure, errors);
        return failure;
    }

    private void ShowFailure(BdSubmitFailure failure, IReadOnlyDictionary<string, string> errors)
    {
        // In a stepped form, go to the step holding the first error.
        var step = CurrentStep;
        if (IsConsecutive && errors.Keys.FirstOrDefault() is { } first)
        {
            var root = first.Split('[', '.')[0];
            var holding = Steps.Index().FirstOrDefault(s => BdFormRules.FieldsById(s.Item).ContainsKey(root), (Index: step, Item: []));
            step = holding.Index;
        }

        Update(state => state with
        {
            Errors = errors,
            Result = failure,
            Step = step,
            ErrorAttempts = state.ErrorAttempts + 1,
        });
        Failed?.Invoke(this, failure);
    }

    /// <summary>Server issues arrive by field id or output key; map them onto field errors with readable messages.</summary>
    private OrderedDictionary<string, string> FieldErrors(IReadOnlyList<BdFormIssue> issues)
    {
        var errors = new OrderedDictionary<string, string>();
        foreach (var issue in issues.Where(issue => issue.FieldId.Length > 0))
        {
            var field = Field(issue.FieldId) ?? _fields.Values.LastOrDefault(field => field.Key == issue.FieldId);
            errors[field?.Id ?? issue.FieldId] = Messages(issue.Reason, field?.Label ?? issue.Label, field);
        }

        return errors;
    }

    private async Task<IReadOnlyDictionary<string, BdJson>> UploadedAsync(
        IReadOnlyDictionary<string, BdJson> scope,
        string prefix,
        IBdFormsBackend backend,
        OrderedDictionary<string, string> errors,
        CancellationToken cancel)
    {
        var next = new OrderedDictionary<string, BdJson>(scope);
        foreach (var (key, value) in scope)
        {
            var path = prefix + key;
            switch (Field(key))
            {
                case { Type: "file_upload" } field when value.ArrayValue is { } files:
                    var stored = new List<BdJson>();
                    foreach (var file in files)
                    {
                        stored.Add((await UploadAsync(field, file, path, backend, errors, cancel))?.ToJson() ?? file);
                    }

                    next[key] = new BdJson.Arr(stored);
                    break;
                case { Type: "image_input" } field:
                    if (await UploadAsync(field, value, path, backend, errors, cancel) is { } image) next[key] = image.Url;
                    break;
                case { Type: "multi_populator" } when value.ArrayValue is { } entries:
                    var list = new List<BdJson>();
                    foreach (var (index, entry) in entries.Index())
                    {
                        list.Add(entry.ObjectValue is { } answers
                            ? new BdJson.Obj(await UploadedAsync(answers, $"{path}[{index}].", backend, errors, cancel))
                            : entry);
                    }

                    next[key] = new BdJson.Arr(list);
                    break;
            }
        }

        return next;
    }

    /// <summary>Null when there's nothing to send, or sending it failed.</summary>
    private async Task<BdUploadedFile?> UploadAsync(
        BdFormField field,
        BdJson value,
        string path,
        IBdFormsBackend backend,
        OrderedDictionary<string, string> errors,
        CancellationToken cancel)
    {
        if (!BdFormRules.IsPendingUpload(value) || PendingFile(value) is not { } file) return null;
        Update(state => state with { UploadingCount = state.UploadingCount + 1 });
        try
        {
            var stored = await backend.UploadAsync(Form, field.Id, file, cancel);
            _pendingFiles.Remove(value["localId"]!.StringValue!);
            return stored;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            errors[path] = error is BdFormsException ? error.Message : $"Couldn't upload {file.Name}.";
            return null;
        }
        finally
        {
            Update(state => state with { UploadingCount = state.UploadingCount - 1 });
        }
    }

    /// <summary>Back to the first step with the starting values.</summary>
    public void Reset()
    {
        if (State.Schema is { } schema) Adopt(schema);
    }
}
