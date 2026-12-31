using BusinessDash;
using BusinessDash.SignIn;
// [bd:devicestore]
using BdStarter.DeviceStore;
// [/bd:devicestore]

namespace BdStarter;

/// <summary>
/// Who's signed in. The token is checked when the app opens: one that BusinessDash no
/// longer takes is dropped, and one that can't be checked (offline) is kept.
/// </summary>
public sealed class AccountViewModel(BdClient? client, SessionStore store) : Observable
{
    private const string DeleteFailed = "Your account couldn't be deleted just now. Please try again in a minute.";

    public bool Checking { get; private set; } = true;

    /// <summary>The signed-in customer's session token, or null.</summary>
    public string? Token { get; private set; }

    /// <summary>What they keep on this computer is filed under it.</summary>
    public string? UserId { get; private set; }
    public string Name { get; private set; } = "";
    public string? FirstName { get; private set; }
    public bool SignedIn => Token is not null;
    public bool Deleting { get; private set; }
    public string? DeleteProblem { get; private set; }
    // [bd:devicestore]

    /// <summary>Signing out, or in as someone else, forgets what the last customer kept here.</summary>
    public OfflineStore? DeviceStore { get; internal set; }
    // [/bd:devicestore]

    public async Task RestoreAsync(CancellationToken cancel = default)
    {
        // Decrypting is Windows' work, and not for the thread that draws.
        var token = await Task.Run(() => store.Token, cancel);
        if (client is not null && token is not null)
        {
            try
            {
                var session = await client.TenantSessionAsync(token, cancel);
                if (session is null)
                {
                    SignOut();
                }
                else
                {
                    Become(token, session.User.DisplayName, session.User.FirstName, session.User.Id);
                    store.SaveName(Name, FirstName, session.User.Id);
                }
            }
            catch (BdException)
            {
                // Offline: keep them signed in with what this computer remembers.
                Become(token, store.Name, store.FirstName, store.UserId);
            }
        }

        Checking = false;
        Changed();
    }

    public void Adopt(BdSignInSession session)
    {
        store.Save(session.SessionToken, session.DisplayName, session.FirstName, session.UserId);
        DeleteProblem = null;
        Become(session.SessionToken, session.DisplayName, session.FirstName, session.UserId);
    }

    private void Become(string? token, string name, string? firstName, string? userId)
    {
        // [bd:devicestore]
        if (UserId is { } previous && previous != userId) DeviceStore?.Forget(previous);
        // [/bd:devicestore]
        (Token, Name, FirstName, UserId) = (token, name, firstName, userId);
        Changed();
    }

    /// <summary>Session tokens are signed, not stored: signing out is forgetting it.</summary>
    public void SignOut()
    {
        // [bd:devicestore]
        if ((UserId ?? store.UserId) is { } owner) DeviceStore?.Forget(owner);
        // [/bd:devicestore]
        store.Clear();
        Become(null, "", null, null);
    }

    /// <summary>Deletes the customer's account with this business, then forgets the token.</summary>
    public async Task DeleteAccountAsync()
    {
        if (client is null || Token is not { } token || Deleting) return;
        Deleting = true;
        DeleteProblem = null;
        Changed();
        try
        {
            await client.DeleteAccountAsync(token);
            SignOut();
        }
        catch (BdHttpException error) when (error.Status == 401)
        {
            SignOut();
            DeleteProblem = "Your sign-in has expired. Sign in again, then delete your account.";
        }
        catch (BdException)
        {
            DeleteProblem = DeleteFailed;
        }

        Deleting = false;
        Changed();
    }
}
