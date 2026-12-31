using System.Text.Json;
using System.Text.Json.Nodes;

namespace BusinessDash;

/// <summary>
/// Every call the JavaScript SDK makes, as <see cref="JsonElement"/>.
/// <code>
/// var api = client.Api(sessionToken: token);
/// var invoices = await api.CustomerPortal.ListInvoicesAsync(new() { ["unpaid"] = "true" });
/// </code>
/// </summary>
/// <remarks>
/// The methods are generated from the JavaScript SDK
/// (<c>Endpoints.generated.cs</c>) and keep its names, so its docs apply. Only
/// the calls a publishable key may make are here, because that is the only key
/// an app can hold. Prefer a typed call (<c>client.ProductsAsync()</c>,
/// <c>client.Portal(…)</c>) where there is one.
/// <para>
/// Pass the tokens the calls need and each call sends the right header.
/// </para>
/// </remarks>
public sealed partial class BdApi(
    BdClient client,
    string? sessionToken = null,
    string? cartVisitor = null,
    string? portalOrganizationId = null,
    string? visitorKey = null,
    string? donorToken = null)
{
    public BdClient Client { get; } = client;

    internal string SiteSegment => Segment(Client.SiteId);

    internal static string Segment(string value) => Uri.EscapeDataString(value);

    internal Task<JsonElement> SendAsync(
        HttpMethod method,
        string path,
        IReadOnlyDictionary<string, string?>? query,
        JsonObject? body,
        BdApiHeader[] headers,
        CancellationToken cancel)
    {
        var sent = new Dictionary<string, string>();
        foreach (var kind in headers)
        {
            var (name, value) = kind switch
            {
                BdApiHeader.Session => ("X-BD-Session-Token", sessionToken),
                BdApiHeader.CartVisitor => ("X-BD-Cart-Visitor", cartVisitor),
                BdApiHeader.PortalOrg => ("X-BD-Customer-Portal-Org", portalOrganizationId),
                BdApiHeader.VisitorKey => ("x-bd-visitor", visitorKey),
                BdApiHeader.AuthSession => ("x-bd-session", sessionToken),
                BdApiHeader.DonorToken => ("x-bd-donor-token", donorToken),
                _ => throw new ArgumentOutOfRangeException(nameof(headers)),
            };
            if (value is not null) sent[name] = value;
        }

        return Client.SendAsync<JsonElement>(method, path, query, body, sent, cancel);
    }
}

/// <summary>The customer headers a call sends, as the JavaScript SDK names them.</summary>
internal enum BdApiHeader
{
    Session,
    CartVisitor,
    PortalOrg,
    VisitorKey,
    AuthSession,
    DonorToken,
}

public static class BdApiExtensions
{
    /// <summary>Every call the JavaScript SDK makes. See <see cref="BdApi"/>.</summary>
    public static BdApi Api(
        this BdClient client,
        string? sessionToken = null,
        string? cartVisitor = null,
        string? portalOrganizationId = null,
        string? visitorKey = null,
        string? donorToken = null) =>
        new(client, sessionToken, cartVisitor, portalOrganizationId, visitorKey, donorToken);
}
