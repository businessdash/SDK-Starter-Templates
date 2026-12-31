// [bd-file:devicestore]
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BusinessDash;

namespace BdStarter.DeviceStore;

/// <summary>
/// The device store: the sync manager this app was made with. It keeps, in JSON files
/// on this computer:
/// <list type="bullet">
/// <item>a copy of the custom-table records each signed-in customer last read, so a
/// screen can show them when BusinessDash can't be reached, and</item>
/// <item>the form submissions they made, until BusinessDash has them, so nothing they
/// add is lost to a dropped connection.</item>
/// </list>
/// Nothing here leaves the computer except through BusinessDash's API, under the
/// customer's own session, so row-level security still decides what each customer
/// gets. Everything is kept per customer, in the Windows user's own app data folder,
/// and forgotten when they sign out. Everything here reads or writes the disk, so call
/// it off the UI thread.
/// </summary>
/// <remarks>
/// What it doesn't do: live updates (a change made elsewhere shows on the next read),
/// or edits and deletes while offline (the starter only adds). The Sync Managers page
/// in the docs says when a full sync engine is worth it.
/// </remarks>
public sealed class OfflineStore(string folder)
{
    private readonly Lock _lock = new();
    private int _sending;

    // Records

    /// <summary>The copy of a table's records saved for a customer, in the order BusinessDash listed them.</summary>
    public IReadOnlyList<JsonElement> Records(string objectName, string owner)
    {
        lock (_lock) return Read(owner).Records.GetValueOrDefault(objectName) ?? [];
    }

    /// <summary>Replaces a customer's copy of a table with what BusinessDash just sent.</summary>
    public void ReplaceRecords(IReadOnlyList<JsonElement> records, string objectName, string owner)
    {
        lock (_lock)
        {
            var kept = Read(owner);
            kept.Records[objectName] = [.. records];
            Write(owner, kept);
        }
    }

    // Queued submissions

    /// <summary>A customer's submissions BusinessDash doesn't have yet, oldest first.</summary>
    /// <param name="form">Only one form's.</param>
    public IReadOnlyList<QueuedItem> Queued(string owner, string? form = null)
    {
        lock (_lock) return [.. Read(owner).Queue.Where(item => form is null || item.Form == form)];
    }

    /// <summary>How many are waiting to be sent, not counting refused ones.</summary>
    public int UnsentCount(string owner) => Queued(owner).Count(item => item.Refusal is null);

    /// <summary>Saves a submission on this computer. <see cref="SendAsync"/> sends it. Null when
    /// the disk wouldn't take it, so the caller can send it straight away instead.</summary>
    public QueuedItem? Enqueue(string form, IReadOnlyDictionary<string, string> data, string owner)
    {
        var item = new QueuedItem(Guid.NewGuid().ToString(), form, data, DateTimeOffset.UtcNow);
        lock (_lock)
        {
            var kept = Read(owner);
            kept.Queue.Add(item);
            return Write(owner, kept) ? item : null;
        }
    }

    /// <summary>Takes a submission off the queue without sending it.</summary>
    public void Remove(string id, string owner) => Change(owner, queue => queue.RemoveAll(item => item.Id == id));

    /// <summary>Puts a refused submission back in line to be sent again.</summary>
    public void Retry(string id, string owner) => Refuse(id, owner, null);

    private void Refuse(string id, string owner, string? refusal) => Change(owner, queue =>
    {
        var index = queue.FindIndex(item => item.Id == id);
        if (index >= 0) queue[index] = queue[index] with { Refusal = refusal };
    });

    /// <summary>
    /// Sends a customer's queued submissions, oldest first, each with its queue id as the
    /// Idempotency-Key, so sending again after a lost reply can't store it twice. Stops at
    /// the first one that couldn't reach BusinessDash; the rest wait for the next try. One
    /// that BusinessDash refused (it broke the form's rules) is kept with the reason, and
    /// not sent again until <see cref="Retry"/>.
    /// </summary>
    public async Task<SendResult> SendAsync(
        string owner, Func<string, IReadOnlyDictionary<string, string>, string, Task> submit)
    {
        var result = new SendResult();
        if (Interlocked.Exchange(ref _sending, 1) == 1) return result;
        try
        {
            // Read again each time: something may be added, or everything forgotten, meanwhile.
            while (Queued(owner).FirstOrDefault(item => item.Refusal is null) is { } item)
            {
                try
                {
                    await submit(item.Form, item.Data, item.Id);
                    Remove(item.Id, owner);
                    result = result with { Sent = result.Sent + 1 };
                }
                catch (BdDecodingException)
                {
                    // It answered yes with a body this version doesn't read: BusinessDash has it.
                    Remove(item.Id, owner);
                    result = result with { Sent = result.Sent + 1 };
                }
                catch (BdException error)
                {
                    if (IsWorthRetrying(error)) return result with { Waiting = true };
                    Refuse(item.Id, owner, Words.Problem(error, "BusinessDash refused it."));
                    result = result with { Refused = result.Refused + 1 };
                }
            }

            return result;
        }
        finally
        {
            Interlocked.Exchange(ref _sending, 0);
        }
    }

    // Signing out

    /// <summary>Forgets everything kept for a customer: their saved records, and anything
    /// they queued that BusinessDash doesn't have yet.</summary>
    public void Forget(string owner)
    {
        lock (_lock)
        {
            try
            {
                File.Delete(PathFor(owner));
            }
            catch (DirectoryNotFoundException)
            {
                // Nothing was ever kept.
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // Held open by something else: empty it instead.
                Write(owner, new Kept());
            }
        }
    }

    /// <summary>The request never reached BusinessDash: read the saved copy instead.</summary>
    public static bool IsUnreachable(Exception error) => error is BdTransportException;

    /// <summary>Worth sending again later: BusinessDash couldn't be reached, was busy, or the
    /// plan needs attention. Anything else is a refusal.</summary>
    public static bool IsWorthRetrying(Exception error) => error switch
    {
        BdHttpException http => http.Status is 408 or 429 or >= 500,
        BdAccessRejectedException => true,
        _ => IsUnreachable(error),
    };

    private void Change(string owner, Action<List<QueuedItem>> change)
    {
        lock (_lock)
        {
            // Forgotten while a send was on its way: don't bring the file back.
            if (!File.Exists(PathFor(owner))) return;
            var kept = Read(owner);
            change(kept.Queue);
            Write(owner, kept);
        }
    }

    private sealed class Kept
    {
        public Dictionary<string, List<JsonElement>> Records { get; init; } = [];
        public List<QueuedItem> Queue { get; init; } = [];
    }

    private Kept Read(string owner) => JsonFile.Read<Kept>(PathFor(owner)) ?? new Kept();
    private bool Write(string owner, Kept kept) => JsonFile.Write(PathFor(owner), kept);

    /// <summary>A file per customer. The id is hashed, so it's always a safe file name.</summary>
    private string PathFor(string owner) =>
        Path.Combine(folder, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(owner)))[..32] + ".json");
}

/// <summary>What one <see cref="OfflineStore.SendAsync"/> did.</summary>
public sealed record SendResult(int Sent = 0, int Refused = 0, bool Waiting = false);

/// <summary>A submission waiting on this computer.</summary>
/// <param name="Id">Also its Idempotency-Key.</param>
/// <param name="Refusal">Why BusinessDash refused it; null while it's waiting to be sent.</param>
public sealed record QueuedItem(
    string Id, string Form, IReadOnlyDictionary<string, string> Data, DateTimeOffset QueuedAt, string? Refusal = null);
