using System.Text.Json;

namespace BusinessDash;

/// <summary>
/// The business's custom database. Reading needs the <c>data_model:read</c>
/// scope. Schema changes go to a <b>draft</b>: <see cref="PlanAsync"/> says what
/// would change and <see cref="PushDraftSchemaAsync"/> uploads it, and neither
/// applies it. Someone promotes the draft in the dashboard, under Site Builder →
/// Site Data → Database.
/// </summary>
public sealed class DataModelResource
{
    private readonly BdClient _client;
    private readonly string _siteId;

    internal DataModelResource(BdClient client, string siteId) => (_client, _siteId) = (client, siteId);

    private string Path(string suffix) => $"sites/{Uri.EscapeDataString(_siteId)}/data-model/{suffix}";

    /// <summary>
    /// One page of records from a table. With row-level security, pass the
    /// signed-in customer's session token and the table's <c>rlsPolicies</c> decide
    /// which rows they get: in this starter, only the todos they added. Tables
    /// marked <c>authenticated</c> need it.
    /// </summary>
    public Task<JsonElement> RecordsAsync(
        string objectName,
        string? cursor = null,
        int? limit = null,
        string? sessionToken = null,
        CancellationToken cancel = default) =>
        _client.GetAsync<JsonElement>(
            Path("records"),
            new Dictionary<string, string?>
            {
                ["object"] = objectName,
                ["cursor"] = cursor,
                ["limit"] = limit?.ToString(),
            },
            sessionToken is null ? null : new Dictionary<string, string> { ["X-BD-Session-Token"] = sessionToken },
            cancel);

    /// <summary>Every record in a table, following the cursor for up to <paramref name="pageLimit"/> pages.</summary>
    public async Task<IReadOnlyList<JsonElement>> AllRecordsAsync(
        string objectName,
        int pageLimit = 50,
        string? sessionToken = null,
        CancellationToken cancel = default)
    {
        var all = new List<JsonElement>();
        string? cursor = null;
        for (var page = 0; page < pageLimit; page++)
        {
            var answer = await RecordsAsync(objectName, cursor, null, sessionToken, cancel).ConfigureAwait(false);
            all.AddRange(answer.At("records").Items());
            cursor = answer.Text("nextCursor");
            if (cursor is null) break;
        }

        return all;
    }

    /// <summary>The live schema.</summary>
    public Task<JsonElement> LiveAsync(CancellationToken cancel = default) =>
        _client.GetAsync<JsonElement>(Path("live"), cancel: cancel);

    /// <summary>
    /// What would change, without changing it. Read the plan before pushing: it
    /// names the changes that drop or expose data.
    /// </summary>
    public Task<JsonElement> PlanAsync(JsonElement schema, CancellationToken cancel = default) =>
        _client.PostAsync<JsonElement>(Path("plan"), new { schema }, cancel: cancel);

    /// <summary>Upload a schema to the draft. Doesn't apply it: promote it in the dashboard.</summary>
    public Task<JsonElement> PushDraftSchemaAsync(JsonElement schema, CancellationToken cancel = default) =>
        _client.PostAsync<JsonElement>(Path("draft-schema"), new { schema }, cancel: cancel);
}

public static class DataModelExtensions
{
    /// <summary>The custom database of <paramref name="siteId"/>, or of the client's own site.</summary>
    public static DataModelResource DataModel(this BdClient client, string? siteId = null) =>
        new(client, siteId ?? client.SiteId);
}
