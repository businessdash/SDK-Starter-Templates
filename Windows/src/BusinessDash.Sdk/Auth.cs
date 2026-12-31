using System.Text.Json;
using System.Text.Json.Serialization;

namespace BusinessDash;

/// <summary>
/// A signed-in customer. The sign-in itself is the <c>BdSignIn</c> control in
/// BusinessDash.Wpf; this checks the session token it handed back.
/// </summary>
public sealed record TenantUser
{
    public required string Id { get; init; }
    public string? Email { get; init; }
    public string? FirstName { get; init; }
    public string? LastName { get; init; }

    /// <summary>"First Last", or the email when BusinessDash has no name.</summary>
    [JsonIgnore]
    public string DisplayName
    {
        get
        {
            var name = string.Join(' ', new[] { FirstName, LastName }.Where(part => !string.IsNullOrEmpty(part)));
            return name.Length > 0 ? name : Email ?? "";
        }
    }
}

public sealed record TenantSession
{
    public required TenantUser User { get; init; }
    public required string OrganizationId { get; init; }
    public string? Role { get; init; }
}

/// <summary><see cref="Auth.DeleteAccountAsync"/>'s answer.</summary>
public sealed record AccountDeleted
{
    public required bool Deleted { get; init; }

    /// <summary>The person's sign-in stays, because another business uses it.</summary>
    public bool SignInKept { get; init; }
}

public static class Auth
{
    private static Dictionary<string, string> Session(string token) => new() { ["x-bd-session"] = token };

    /// <summary>
    /// Who a session token belongs to, or null when BusinessDash no longer takes
    /// it (expired, or another business's). Throws <see cref="BdException"/> when
    /// it can't be reached, so a caller can keep the token through a network blip.
    /// </summary>
    /// <remarks>There is no sign-out call. Session tokens are signed, not stored,
    /// so signing out is forgetting the token.</remarks>
    public static async Task<TenantSession?> TenantSessionAsync(
        this BdClient client, string sessionToken, CancellationToken cancel = default)
    {
        var answer = await client.GetAsync<JsonElement>("auth/me", headers: Session(sessionToken), cancel: cancel)
            .ConfigureAwait(false);
        return answer.ValueKind == JsonValueKind.Null ? null : BdClient.Read<TenantSession>(answer, "auth/me");
    }

    /// <summary>
    /// Deletes the signed-in customer's account with this business: their
    /// customer record, applications, settings and cart, and their sign-in unless
    /// another business still uses it. Orders and invoices stay with the
    /// business. The token stops working.
    /// </summary>
    /// <exception cref="BdHttpException">Status 401 when the session has already
    /// expired: sign in again, then delete.</exception>
    public static Task<AccountDeleted> DeleteAccountAsync(
        this BdClient client, string sessionToken, CancellationToken cancel = default) =>
        client.PostAsync<AccountDeleted>("auth/customer/delete-account", null, Session(sessionToken), cancel);
}
