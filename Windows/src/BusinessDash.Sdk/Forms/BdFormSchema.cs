using System.Text.Json;

namespace BusinessDash.Forms;

/// <summary>
/// A Live form as BD publishes it: <c>GET /api/package/v1/forms/{slug}</c>.
/// </summary>
/// <remarks>
/// The full builder tree, not a flattened field list: layout containers,
/// condition blocks, either/or branches, repeaters, and each field's own
/// configuration. The renderer needs all of it to show the form the way the BD
/// builder previews it.
/// </remarks>
public sealed class BdFormSchema
{
    public required string Id { get; init; }
    public required string Slug { get; init; }

    /// <summary>The form's name. BD publishes <c>name</c>; older payloads used <c>title</c>.</summary>
    public string? Title { get; init; }
    public string? Description { get; init; }
    public required IReadOnlyList<BdFormField> Fields { get; init; }
    public BdFormSettings Settings { get; init; } = new();

    /// <summary>The org's avatar, present only when the form opts into showing it.</summary>
    public string? OrgIcon { get; init; }
    public IReadOnlyList<BdFormAction> Actions { get; init; } = [];

    /// <summary>
    /// Non-sensitive business functions, published so <c>calculation</c> fields
    /// compute live. Sensitive ones are computed by the server on submit.
    /// </summary>
    public IReadOnlyList<BdBusinessFunction> BusinessFunctions { get; init; } = [];

    /// <summary>Reads a published form. Throws a <see cref="JsonException"/> when the text isn't JSON.</summary>
    public static BdFormSchema FromJson(string text) => FromJson(BdJson.Parse(text));

    public static BdFormSchema FromJson(BdJson json) => new()
    {
        Id = json["id"]?.StringValue ?? "",
        Slug = json["slug"]?.StringValue ?? "",
        Title = json["name"]?.StringValue ?? json["title"]?.StringValue,
        Description = json["description"]?.StringValue,
        Fields = BdFormField.ListFrom(json["fields"]) ?? [],
        Settings = FormsJson.Lenient<BdFormSettings>(json["settings"]) ?? new BdFormSettings(),
        OrgIcon = json["orgIcon"]?.StringValue,
        Actions = FormsJson.Lenient<List<BdFormAction>>(json["actions"]) ?? [],
        BusinessFunctions = FormsJson.Lenient<List<BdBusinessFunction>>(json["businessFunctions"]) ?? [],
    };
}

/// <param name="Animation"><c>none</c>, <c>fade</c>, <c>slide</c>, <c>scale</c> or <c>scroll</c>.</param>
/// <param name="IsConsecutive">One top-level element per step, with Next and Back.</param>
/// <param name="ProgressStyle"><c>bar</c> or <c>steps</c>.</param>
/// <param name="UrlSafety">The org is entitled to link-safety checks on <c>url</c> fields.</param>
public sealed record BdFormSettings(
    string? Animation = null,
    bool? IsConsecutive = null,
    bool? ShowProgress = null,
    string? ProgressStyle = null,
    BdFormSettings.ExitConfirmation? ExitConfirm = null,
    bool? UrlSafety = null)
{
    public sealed record ExitConfirmation(bool? Enabled = null, string? Message = null);
}

/// <summary>A post-submit action, previewed so a form can say "you'll get coupon X".</summary>
public sealed record BdFormAction(string Type, BdFormAction.CouponPreview? Coupon = null)
{
    public sealed record CouponPreview(string? Code = null, string? Notice = null, string? FinePrint = null);
}

public sealed record BdBusinessFunction(
    string Id,
    string Slug,
    IReadOnlyList<BdBusinessFunction.Input> Inputs,
    IReadOnlyList<BdBusinessFunction.Output> Outputs)
{
    /// <param name="Type"><c>number</c>, <c>text</c>, <c>boolean</c>, <c>date</c>, <c>object</c> or <c>any</c>.</param>
    public sealed record Input(string Key, string Type, string? Label = null, bool? Required = null, BdJson? Default = null)
    {
        public BdJson? Default { get; init; } = FormsJson.NotNull(Default);
    }

    public sealed record Output(string Key, string Type, string Formula, string? Label = null, BdJson? Fallback = null)
    {
        public BdJson? Fallback { get; init; } = FormsJson.NotNull(Fallback);
    }
}

/// <summary>
/// A visibility rule on a <c>condition_block</c>, or on an <c>input_group</c>
/// (which makes a whole page conditional in a stepped form).
/// </summary>
/// <param name="Operator">Legacy single clause, read as the first clause.</param>
/// <param name="Match"><c>all</c> (default) or <c>any</c>.</param>
/// <param name="MatchField">
/// For a <c>collection_select</c> source: compare this column of the chosen
/// record (<c>__label__</c> = its label) instead of the stored record id.
/// </param>
public sealed record BdConditionRule(
    string? FieldId = null,
    string? Operator = null,
    string? Value = null,
    IReadOnlyList<BdConditionRule.Clause>? Clauses = null,
    string? Match = null,
    string? MatchField = null)
{
    public sealed record Clause(string Operator, string? Value = null);
}

/// <summary>
/// One node of the form tree: an input, a static block, or a container.
/// </summary>
/// <remarks>
/// <see cref="Type"/> stays a string. A form built tomorrow can use an element
/// this build has never heard of, and the right behaviour then is to read it,
/// keep its value, and fall back to a plain text input, not to fail the form.
/// </remarks>
public sealed class BdFormField : IEquatable<BdFormField>
{
    private BdFormField(BdJson raw)
    {
        Raw = raw;
        string? Text(string key) => raw[key]?.StringValue;
        bool? Flag(string key) => raw[key]?.BoolValue;
        T? Config<T>(string key) where T : class => FormsJson.Lenient<T>(raw[key]);

        Id = Text("id") ?? Guid.NewGuid().ToString();
        Type = Text("type") ?? "text";
        Label = Text("label") ?? "";
        Required = Flag("required") ?? false;
        Key = Text("key");
        OutputKey = Text("outputKey");
        Content = Text("content");
        MoreContent = Text("moreContent");
        Placeholder = Text("placeholder");
        HelpText = Text("helpText");
        StepTitle = Text("stepTitle");
        RegexPattern = Text("regexPattern");
        Options = raw["options"]?.ArrayValue is null ? null : raw["options"]!.StringArray;
        OptionIcons = Config<Dictionary<string, string>>("optionIcons");
        DefaultValue = FormsJson.NotNull(raw["defaultValue"]);
        Display = Text("display");
        AllowCustom = Flag("allowCustom");
        AllowDecimal = Flag("allowDecimal");
        AllowNegative = Flag("allowNegative");
        MustBeTrue = Flag("mustBeTrue");
        Autocomplete = Text("autocomplete");
        ConcurrentReveal = Flag("concurrentReveal");
        ShowGroupLabel = Flag("showGroupLabel");
        ExplodeOptions = Flag("explodeOptions");
        ExplodeMonthYear = Flag("explodeMonthYear");
        ReferenceFieldId = Text("referenceFieldId");
        ConditionRule = Config<BdConditionRule>("conditionRule");
        Validation = Config<BdValidationConfig>("validation");
        Children = ListFrom(raw["children"]);
        EmailConfig = Config<BdEmailConfig>("emailConfig");
        NameConfig = Config<BdNameConfig>("nameConfig");
        PhoneConfig = Config<BdPhoneConfig>("phoneConfig");
        TextareaConfig = Config<BdTextareaConfig>("textareaConfig");
        RichTextConfig = Config<BdRichTextConfig>("richTextConfig");
        SliderConfig = Config<BdSliderConfig>("sliderConfig");
        ImageConfig = Config<BdImageConfig>("imageConfig");
        FileConfig = Config<BdFileConfig>("fileConfig");
        IconConfig = Config<BdIconConfig>("iconConfig");
        ImageInputConfig = Config<BdImageInputConfig>("imageInputConfig");
        FlexConfig = Config<BdFlexConfig>("flexConfig");
        StarRatingConfig = Config<BdStarRatingConfig>("starRatingConfig");
        DateRangeConfig = Config<BdDateRangeConfig>("dateRangeConfig");
        OrConditionConfig = Config<BdOrConditionConfig>("orConditionConfig");
        TimeConfig = Config<BdTimeConfig>("timeConfig");
        ChoiceConfig = Config<BdChoiceConfig>("choiceConfig");
        ListConfig = Config<BdListConfig>("listConfig");
        PopulatorConfig = Config<BdPopulatorConfig>("populatorConfig");
        UnitConfig = Config<BdUnitConfig>("unitConfig");
        CurrencyConfig = Config<BdCurrencyConfig>("currencyConfig");
        TableConfig = Config<BdTableConfig>("tableConfig");
        CalculationConfig = Config<BdCalculationConfig>("calculationConfig");
        PaymentConfig = Config<BdPaymentConfig>("paymentConfig");
        ServiceConfig = Config<BdServiceConfig>("serviceConfig");
        ScheduleConfig = Config<BdScheduleConfig>("scheduleConfig");
        CollectionSelectConfig = Config<BdCollectionSelectConfig>("collectionSelectConfig");
        MonthYearConfig = Config<BdMonthYearConfig>("monthYearConfig");
    }

    /// <summary>A field from its JSON: a published form's, or one defined in the app.</summary>
    public static BdFormField FromJson(BdJson json) => new(json);

    /// <inheritdoc cref="FromJson(BdJson)"/>
    public static BdFormField FromJson(string text) => new(BdJson.Parse(text));

    internal static IReadOnlyList<BdFormField>? ListFrom(BdJson? json) =>
        json?.ArrayValue?.Where(item => item is BdJson.Obj).Select(FromJson).ToList();

    /// <summary>The element as received. Two fields are equal when this is.</summary>
    public BdJson Raw { get; }
    public string Id { get; }
    public string Type { get; }
    public string Label { get; }
    public bool Required { get; }

    /// <summary>The published output key: what the submission sends this value under.</summary>
    public string? Key { get; }
    public string? OutputKey { get; }
    public string? Content { get; }
    public string? MoreContent { get; }
    public string? Placeholder { get; }
    public string? HelpText { get; }
    public string? StepTitle { get; }
    public string? RegexPattern { get; }
    public IReadOnlyList<string>? Options { get; }
    public IReadOnlyDictionary<string, string>? OptionIcons { get; }
    public BdJson? DefaultValue { get; }

    /// <summary>
    /// Render variant: <c>checkbox</c> on a boolean, <c>dropdown</c> on a
    /// checkbox group, <c>combobox</c> on a select. Never changes the value's shape.
    /// </summary>
    public string? Display { get; }
    public bool? AllowCustom { get; }
    public bool? AllowDecimal { get; }
    public bool? AllowNegative { get; }

    /// <summary>Consent: the value must be <c>true</c> to submit.</summary>
    public bool? MustBeTrue { get; }
    public string? Autocomplete { get; }
    public bool? ConcurrentReveal { get; }
    public bool? ShowGroupLabel { get; }
    public bool? ExplodeOptions { get; }
    public bool? ExplodeMonthYear { get; }
    public string? ReferenceFieldId { get; }
    public BdConditionRule? ConditionRule { get; }
    public BdValidationConfig? Validation { get; }
    public IReadOnlyList<BdFormField>? Children { get; }
    public BdEmailConfig? EmailConfig { get; }
    public BdNameConfig? NameConfig { get; }
    public BdPhoneConfig? PhoneConfig { get; }
    public BdTextareaConfig? TextareaConfig { get; }
    public BdRichTextConfig? RichTextConfig { get; }
    public BdSliderConfig? SliderConfig { get; }
    public BdImageConfig? ImageConfig { get; }
    public BdFileConfig? FileConfig { get; }
    public BdIconConfig? IconConfig { get; }
    public BdImageInputConfig? ImageInputConfig { get; }
    public BdFlexConfig? FlexConfig { get; }
    public BdStarRatingConfig? StarRatingConfig { get; }
    public BdDateRangeConfig? DateRangeConfig { get; }
    public BdOrConditionConfig? OrConditionConfig { get; }
    public BdTimeConfig? TimeConfig { get; }
    public BdChoiceConfig? ChoiceConfig { get; }
    public BdListConfig? ListConfig { get; }
    public BdPopulatorConfig? PopulatorConfig { get; }
    public BdUnitConfig? UnitConfig { get; }
    public BdCurrencyConfig? CurrencyConfig { get; }
    public BdTableConfig? TableConfig { get; }
    public BdCalculationConfig? CalculationConfig { get; }
    public BdPaymentConfig? PaymentConfig { get; }
    public BdServiceConfig? ServiceConfig { get; }
    public BdScheduleConfig? ScheduleConfig { get; }
    public BdCollectionSelectConfig? CollectionSelectConfig { get; }
    public BdMonthYearConfig? MonthYearConfig { get; }

    /// <summary>The key this value is submitted under.</summary>
    public string SubmissionKey => Key ?? Id;

    public bool Equals(BdFormField? other) =>
        ReferenceEquals(this, other) || (other is not null && other.Id == Id && other.Raw == Raw);

    public override bool Equals(object? other) => Equals(other as BdFormField);
    public override int GetHashCode() => Id.GetHashCode(StringComparison.Ordinal);
    public override string ToString() => $"BdFormField({Type} {Id})";
}

public sealed record BdValidationConfig(double? Min = null, double? Max = null);

public sealed record BdEmailConfig(bool? BusinessOnly = null);

public sealed record BdNameConfig(bool? Prefix = null, bool? Middle = null, bool? Suffix = null, bool? Nicknames = null);

public sealed record BdPhoneConfig(string? Format = null, bool? International = null, bool? ShowFlags = null);

public sealed record BdTextareaConfig(int? Rows = null, bool? Resizable = null);

public sealed record BdRichTextConfig(double? MinHeight = null);

/// <param name="Unit"><c>currency</c>, <c>percent</c> or absent.</param>
public sealed record BdSliderConfig(double? Min = null, double? Max = null, double? Step = null, string? Unit = null);

public sealed record BdImageConfig(string? Src = null, string? Alt = null, double? Width = null, double? Height = null);

/// <param name="MaxSize">Megabytes.</param>
public sealed record BdFileConfig(IReadOnlyList<string>? AllowedTypes = null, int? MaxFiles = null, double? MaxSize = null);

public sealed record BdIconConfig(string? Set = null, IReadOnlyList<string>? AllowedIcons = null, int? Columns = null);

/// <param name="MaxSize">Megabytes; 5 when absent.</param>
/// <param name="Sources"><c>both</c>, <c>upload</c> or <c>url</c>.</param>
public sealed record BdImageInputConfig(
    IReadOnlyList<string>? AllowedTypes = null, double? MaxSize = null, bool? ShowPreview = null, string? Sources = null);

public sealed record BdFlexConfig(string? Justify = null, string? Align = null, double? Gap = null);

public sealed record BdStarRatingConfig(int? MaxStars = null, double? DefaultValue = null);

public sealed record BdDateRangeConfig(bool? AllowSameDay = null);

public sealed record BdOrConditionConfig(string? LeftLabel = null, string? RightLabel = null);

/// <param name="Mode"><c>simple</c>, <c>time_block</c> or <c>appointment</c>.</param>
/// <param name="Format"><c>12h</c> or <c>24h</c>.</param>
public sealed record BdTimeConfig(string? Mode = null, string? Format = null, int? StepMinutes = null);

/// <param name="Mode"><c>single</c> or <c>multi</c>.</param>
public sealed record BdChoiceConfig(string? Mode = null, IReadOnlyList<BdChoiceConfig.Option>? Options = null)
{
    public sealed record Option(
        string Label,
        string? Icon = null,
        string? ImageUrl = null,
        string? Price = null,
        string? Description = null,
        string? ProductId = null,
        string? Href = null);
}

/// <param name="Variant"><c>bullets</c> or <c>details</c>.</param>
public sealed record BdListConfig(string? Variant = null, string? Title = null, IReadOnlyList<BdListConfig.Item>? Items = null)
{
    public sealed record Item(string Text, string? Description = null, string? Icon = null);
}

public sealed record BdPopulatorConfig(
    int? MaxInstances = null, int? MinInstances = null, string? AddButtonLabel = null, string? ItemLabel = null);

/// <param name="Mode"><c>select</c> or <c>fixed</c>.</param>
public sealed record BdUnitConfig(
    string? Category = null,
    IReadOnlyList<string>? Units = null,
    string? Mode = null,
    string? DefaultUnit = null,
    string? OutputUnit = null,
    bool? AllowDecimal = null);

public sealed record BdCurrencyConfig(
    string? Currency = null, string? Symbol = null, bool? AllowNegative = null, bool? AllowDecimal = null);

public sealed record BdTableConfig(
    IReadOnlyList<BdTableConfig.Column>? Columns = null,
    IReadOnlyList<BdTableConfig.Row>? Rows = null,
    int? HighlightColumn = null)
{
    /// <param name="Type"><c>text</c> or <c>check</c>.</param>
    /// <param name="Align"><c>left</c>, <c>center</c> or <c>right</c>.</param>
    public sealed record Column(string Header, string? Type = null, string? Align = null);

    public sealed record Row(IReadOnlyList<string>? Cells = null);
}

/// <param name="Mode"><c>formula</c> or <c>function</c>.</param>
/// <param name="Sensitive">Computed by the server only; no value until submit.</param>
public sealed record BdCalculationConfig(
    string? Mode = null,
    string? Formula = null,
    string? FunctionId = null,
    string? OutputKey = null,
    IReadOnlyList<BdCalculationConfig.Binding>? InputMap = null,
    BdCalculationConfig.DisplayFormat? Display = null,
    bool? Sensitive = null)
{
    public sealed record Binding(string Variable, string FieldId);

    public sealed record DisplayFormat(bool? Show = null, string? Prefix = null, string? Suffix = null, int? Decimals = null);
}

/// <param name="Mode"><c>card_on_file</c> or <c>deposit</c>.</param>
public sealed record BdPaymentConfig(
    string? Mode = null, int? AmountCents = null, string? Currency = null, string? ButtonLabel = null, string? Description = null);

public sealed record BdServiceConfig(IReadOnlyList<BdServiceConfig.Option>? Options = null, bool? Multi = null)
{
    public sealed record Option(string Id, string Title, double? EstimatedHours = null);
}

/// <param name="Mode"><c>availability</c> (default) or <c>auto</c> (instant booking).</param>
public sealed record BdScheduleConfig(
    string? Mode = null,
    bool? AllowAsap = null,
    IReadOnlyList<string>? Days = null,
    IReadOnlyList<string>? TimeWindows = null,
    bool? GranularTimes = null,
    bool? AllowNotes = null,
    double? DurationMinutes = null);

public sealed record BdCollectionSelectConfig(
    string? CollectionKey = null,
    string? LabelField = null,
    string? ImageField = null,
    string? ValueMode = null,
    string? ValueField = null,
    bool? Multi = null);

public sealed record BdMonthYearConfig(int? MinYear = null, int? MaxYear = null);

/// <summary>Element type names, as BD stores them.</summary>
public static class BdFieldType
{
    /// <summary>
    /// Never required-checked: layout, static copy, and values the visitor
    /// doesn't type (a calculation, a hidden reference, a stepper's count).
    /// </summary>
    public static bool IsStaticOrLayout(string type) => IsLayoutOnly(type) || type is "stepper" or "calculation";

    /// <summary>Carries no submitted value at all.</summary>
    public static bool IsLayoutOnly(string type) => type is
        "title" or "subtitle" or "separator" or "flex_row" or "input_group" or "condition_block" or
        "or_condition" or "image" or "richtext" or "body_text" or "bullet_list" or "table" or "reference_value";

    /// <summary>Static elements the field row draws no heading for.</summary>
    public static bool HasNoLabel(string type) => type is
        "title" or "subtitle" or "separator" or "richtext" or "body_text" or "bullet_list" or "table";

    /// <summary>Holds other elements.</summary>
    public static bool IsContainer(string type) => type is
        "input_group" or "flex_row" or "condition_block" or "or_condition";
}
