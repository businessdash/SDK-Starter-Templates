using System.Globalization;

namespace BusinessDash;

/// <summary>What a person can join a program as, such as tester or reviewer.</summary>
public sealed record AccessRole
{
    public required string Key { get; init; }
    public required string Label { get; init; }
}

/// <summary>A beta, early access list or waitlist the business runs from its dashboard.</summary>
public sealed record AccessProgram
{
    public required string Key { get; init; }

    /// <summary><c>beta</c>, <c>early_access</c> or <c>waitlist</c>.</summary>
    public required string Kind { get; init; }
    public required string Name { get; init; }
    public string? Description { get; init; }

    /// <summary>Taking new requests. A closed program still answers who's in.</summary>
    public required bool IsOpen { get; init; }
    public IReadOnlyList<AccessRole> Roles { get; init; } = [];
}

/// <summary>Where to go once they're in.</summary>
public sealed record AccessLinks
{
    public string? Testflight { get; init; }
    public string? GooglePlay { get; init; }
    /// <summary>A free Google group's join page. Google Play lets testers in through it, so it comes before <see cref="GooglePlay"/>.</summary>
    public string? GoogleGroup { get; init; }
    public string? Web { get; init; }
    public string? Discord { get; init; }
}

/// <summary>Where the signed-in customer stands in a program.</summary>
public sealed record AccessStanding
{
    /// <summary><c>none</c> until they apply, then <c>pending</c>, <c>approved</c> or <c>declined</c>.</summary>
    public required string Status { get; init; }
    public string? Role { get; init; }
    public string? AppliedAt { get; init; }

    /// <summary>Sent only when they're approved.</summary>
    public AccessLinks? Links { get; init; }

    public bool IsApproved => Status == "approved";
}

public sealed record AccessAnswer
{
    public required AccessProgram Program { get; init; }

    /// <summary>Null when nobody is signed in.</summary>
    public AccessStanding? Standing { get; init; }

    /// <summary>Signed in, taking requests, and not already asked or in.</summary>
    public bool CanApply => Program.IsOpen && Standing?.Status == "none";
}

/// <summary>Beta sign-up.</summary>
/// <example><code>
/// var answer = await client.AccessProgramAsync("my-beta", sessionToken);
/// if (answer.CanApply) await client.ApplyForAccessAsync("my-beta", sessionToken, role: "tester");
/// </code></example>
public static class Access
{
    /// <summary>The program and where the customer stands in it. Works signed out,
    /// and a session that has expired reads as signed out.</summary>
    public static async Task<AccessAnswer> AccessProgramAsync(
        this BdClient client, string program, string? sessionToken = null, CancellationToken cancel = default)
    {
        var path = Path(program);
        if (!string.IsNullOrEmpty(sessionToken))
        {
            try
            {
                return await client.GetAsync<AccessAnswer>(path, headers: Session(sessionToken), cancel: cancel)
                    .ConfigureAwait(false);
            }
            catch (BdHttpException error) when (error is { Status: 401, Code: "session_token_invalid" })
            {
                // Asked again below, signed out.
            }
        }

        return await client.GetAsync<AccessAnswer>(path, cancel: cancel).ConfigureAwait(false);
    }

    /// <summary>
    /// Ask to join. It needs the customer's session, so show <c>BdSignIn</c> first.
    /// Asking twice is harmless: it answers with the first request.
    /// </summary>
    /// <param name="role">A role's key; the program's first when null.</param>
    /// <param name="note">What they want to tell the business.</param>
    /// <exception cref="BdHttpException">401 when the session has expired.</exception>
    public static Task<AccessAnswer> ApplyForAccessAsync(
        this BdClient client,
        string program,
        string sessionToken,
        string? role = null,
        string? note = null,
        string? device = null,
        string? source = "windows",
        string? locale = null,
        CancellationToken cancel = default) =>
        client.PostAsync<AccessAnswer>(
            Path(program),
            new { role, note, source, device, locale = locale ?? CultureInfo.CurrentUICulture.Name },
            Session(sessionToken),
            cancel);

    private static string Path(string program) => $"auth/access/{Uri.EscapeDataString(program)}";

    private static Dictionary<string, string> Session(string token) => new() { ["x-bd-session"] = token };
}
