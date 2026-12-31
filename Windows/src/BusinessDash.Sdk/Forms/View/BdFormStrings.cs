namespace BusinessDash.Forms;

/// <summary>
/// Every word a form shows that isn't from the form itself. Replace any to
/// reword or localize: <c>new BdFormStrings { Submit = "Send" }</c>. Validation
/// messages go through <see cref="Messages"/>. <c>{0}</c> marks where a value goes.
/// </summary>
public sealed record BdFormStrings
{
    public string Next { get; init; } = "Next";
    public string Back { get; init; } = "Back";
    public string Submit { get; init; } = "Submit";
    public string Sending { get; init; } = "Sending…";
    public string SuccessTitle { get; init; } = "Thank you";
    public string SuccessMessage { get; init; } = "Your response was received.";
    public string SubmitAnother { get; init; } = "Submit another response";
    public string ErrorNotice { get; init; } = "Please complete the highlighted field(s).";
    public string Loading { get; init; } = "Loading form…";
    public string LoadFailed { get; init; } = "This form couldn't be loaded.";
    public string Retry { get; init; } = "Try again";
    public string StepOf { get; init; } = "Step {0} of {1}";
    public string Select { get; init; } = "Select…";
    public string Search { get; init; } = "Search";
    public string NoResults { get; init; } = "No matches";
    public string UseCustom { get; init; } = "Use “{0}”";
    public string Done { get; init; } = "Done";
    public string Clear { get; init; } = "Clear";
    public string Cancel { get; init; } = "Cancel";
    public string AddAnother { get; init; } = "Add another";
    public string Entry { get; init; } = "Entry";
    public string RemoveEntry { get; init; } = "Remove entry";
    public string FillOneSide { get; init; } = "Fill at least one side";
    public string Or { get; init; } = "OR";
    public string YesNo { get; init; } = "Yes / No";
    public string Start { get; init; } = "Start";
    public string End { get; init; } = "End";
    public string Date { get; init; } = "Date";
    public string Time { get; init; } = "Time";
    public string SelectTime { get; init; } = "Select time";
    public string Month { get; init; } = "Month";
    public string Year { get; init; } = "Year";
    public string NamePrefix { get; init; } = "Title";
    public string FirstName { get; init; } = "First name";
    public string MiddleName { get; init; } = "Middle name";
    public string LastName { get; init; } = "Last name";
    public string NameSuffix { get; init; } = "Suffix";
    public string Nicknames { get; init; } = "Nicknames";
    public string NicknamesPlaceholder { get; init; } = "Johnny, JM (separate with commas)";
    public string AddressLine1 { get; init; } = "Address Line 1";
    public string AddressLine2 { get; init; } = "Address Line 2";
    public string City { get; init; } = "City";
    public string State { get; init; } = "State";
    public string SelectState { get; init; } = "Select state";
    public string Zip { get; init; } = "Zip";
    public string CustomColor { get; init; } = "Custom color";
    public string HexColor { get; init; } = "Hex color";
    public string UploadsOnSubmit { get; init; } = "Uploads on submit";
    public string Upload { get; init; } = "Upload";
    public string PasteURL { get; init; } = "Paste URL";
    public string RemoveFile { get; init; } = "Remove";
    public string AddTag { get; init; } = "Add a tag";
    public string RemoveTag { get; init; } = "Remove {0}";
    public string Asap { get; init; } = "As soon as possible";
    public string PreferredDays { get; init; } = "Preferred days";
    public string PreferredTimes { get; init; } = "Preferred times";
    public string SchedulingNotes { get; init; } = "Anything we should know about timing?";
    public string LoadingTimes { get; init; } = "Loading available times…";
    public string NoOpenTimes { get; init; } = "No open times in the next few weeks.";
    public string LoadingOptions { get; init; } = "Loading options…";
    public string CalculatedOnSubmit { get; init; } = "Calculated on submit.";
    public string CardOnFile { get; init; } = "Card on file";
    public string Deposit { get; init; } = "Deposit";
    public string AddCard { get; init; } = "Add card";
    public string CardSaved { get; init; } = "Card saved";
    public string SearchIcons { get; init; } = "Search icons…";
    public string View { get; init; } = "View";
    public string Hour { get; init; } = "hr";
    public string Hours { get; init; } = "hrs";
    public string RatingOf { get; init; } = "{0} of {1}";
    public string Increase { get; init; } = "Increase";
    public string Decrease { get; init; } = "Decrease";
    public string CouponApplied { get; init; } = "Coupon {0} will be applied to this submission.";
    public string ExitTitle { get; init; } = "Leave this form?";
    public string ExitMessage { get; init; } = "Your answers haven't been sent.";
    public string Bold { get; init; } = "Bold";
    public string Italic { get; init; } = "Italic";
    public string Strikethrough { get; init; } = "Strikethrough";
    public string BulletList { get; init; } = "Bulleted list";
    public string NumberedList { get; init; } = "Numbered list";
    public string ChooseFiles { get; init; } = "Choose files";
    public string ChooseImage { get; init; } = "Choose an image";
    public string DropFiles { get; init; } = "or drop them here";
    public string RequiredHint { get; init; } = "required";

    /// <summary>The two sides of an either/or question the form doesn't name.</summary>
    public string OptionLetter { get; init; } = "Option {0}";

    public IReadOnlyDictionary<string, string> DayNames { get; init; } = new Dictionary<string, string>
    {
        ["mon"] = "Mon", ["tue"] = "Tue", ["wed"] = "Wed", ["thu"] = "Thu", ["fri"] = "Fri", ["sat"] = "Sat", ["sun"] = "Sun",
    };

    public IReadOnlyDictionary<string, string> TimeWindowNames { get; init; } = new Dictionary<string, string>
    {
        ["morning"] = "Morning", ["afternoon"] = "Afternoon", ["evening"] = "Evening",
        ["morning_8_10"] = "8–10 AM", ["morning_10_12"] = "10 AM–12 PM",
        ["afternoon_12_2"] = "12–2 PM", ["afternoon_2_4"] = "2–4 PM",
        ["evening_4_6"] = "4–6 PM", ["evening_6_8"] = "6–8 PM",
    };

    public IReadOnlyList<string> HappinessNames { get; init; } = ["Very unhappy", "Unhappy", "Neutral", "Happy", "Very happy"];

    /// <summary>Validation messages, by (reason, label, field): <c>required</c>, <c>format</c>, <c>max</c>, …</summary>
    public Func<string, string, BdFormField?, string> Messages { get; init; } = BdFormMessages.Message;
}
