namespace BusinessDash.Forms;

/// <summary>
/// Where a field's value lives: at the top level, or inside an entry of a
/// repeater (and of a repeater inside that).
/// </summary>
public sealed class BdFieldPath(string fieldId, IReadOnlyList<BdFieldPath.Entry>? entries = null) : IEquatable<BdFieldPath>
{
    public readonly record struct Entry(string RepeaterId, int Index);

    public string FieldId { get; } = fieldId;
    public IReadOnlyList<Entry> Entries { get; } = entries ?? [];

    /// <summary>The key its error is stored under: <c>children[1].age</c>.</summary>
    public string Key => string.Concat(Entries.Select(entry => $"{entry.RepeaterId}[{entry.Index}].")) + FieldId;

    /// <summary>The entries a field inside this repeater's entry sits in.</summary>
    public IReadOnlyList<Entry> In(int index) => [.. Entries, new Entry(FieldId, index)];

    public static implicit operator BdFieldPath(string fieldId) => new(fieldId);

    public bool Equals(BdFieldPath? other) => other is not null && other.Key == Key;
    public override bool Equals(object? other) => Equals(other as BdFieldPath);
    public override int GetHashCode() => Key.GetHashCode(StringComparison.Ordinal);
    public override string ToString() => Key;
}

public enum BdLoadStatus
{
    Idle,
    Loading,
    Ready,
    Failed,
}

/// <summary>Something fetched while the form is open: an open booking time, a collection's records.</summary>
public sealed record BdLoadState<T>(BdLoadStatus Status, IReadOnlyList<T> Items, string? Error = null)
{
    internal static BdLoadState<T> Loading { get; } = new(BdLoadStatus.Loading, []);
    internal static BdLoadState<T> Ready(IReadOnlyList<T> items) => new(BdLoadStatus.Ready, items);
    internal static BdLoadState<T> Failed(string error) => new(BdLoadStatus.Failed, [], error);
}

/// <summary>Sent with every submit.</summary>
/// <param name="Source">Where the submission came from.</param>
public sealed record BdSubmitOptions(
    string? SubmitterEmail = null,
    string? SubmitterName = null,
    bool DryRun = false,
    string? Source = "windows-app",
    string? Referrer = null,
    IReadOnlyDictionary<string, BdJson>? Metadata = null);

/// <summary>Everything a form UI draws from, as one snapshot that never changes.</summary>
public sealed record BdFormState
{
    private static readonly IReadOnlyDictionary<string, BdJson> NoValues = new Dictionary<string, BdJson>();
    private static readonly IReadOnlyDictionary<string, string> NoErrors = new Dictionary<string, string>();

    public BdLoadStatus Status { get; init; }

    /// <summary>Why the form didn't load, when <see cref="Status"/> is Failed.</summary>
    public string? LoadError { get; init; }
    public BdFormSchema? Schema { get; init; }
    public IReadOnlyDictionary<string, BdJson> Values { get; init; } = NoValues;

    /// <summary>Field path key → message, in the order the fields appear.</summary>
    public IReadOnlyDictionary<string, string> Errors { get; init; } = NoErrors;
    public int Step { get; init; }
    public bool IsSubmitting { get; init; }
    public int UploadingCount { get; init; }
    public BdSubmitResult? Result { get; init; }

    /// <summary>
    /// The visitor has tried to submit or advance: from then on required
    /// errors show as they edit, not just on the next attempt.
    /// </summary>
    public bool HasAttempted { get; init; }

    /// <summary>Goes up each time an attempt surfaces errors, so a view can move to the first one.</summary>
    public int ErrorAttempts { get; init; }
    public IReadOnlyDictionary<string, BdLoadState<BdCollectionOption>> CollectionOptions { get; init; } =
        new Dictionary<string, BdLoadState<BdCollectionOption>>();
    public IReadOnlyDictionary<string, BdLoadState<string>> ScheduleSlots { get; init; } =
        new Dictionary<string, BdLoadState<string>>();
}
