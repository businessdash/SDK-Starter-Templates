using System.Text;

namespace BdStarter;

/// <summary>
/// The signed-in customer's session token, encrypted. Unlike the cart's visitor id,
/// the token is a secret: it reads the customer's jobs and invoices. Their name sits
/// beside it in the clear, to show while offline.
/// </summary>
public sealed class SessionStore(ILocalStore store, ISecretBox box)
{
    public string? Token
    {
        get
        {
            try
            {
                return store.Get("session.token") is { } saved
                    && box.Unprotect(Convert.FromBase64String(saved)) is { } plain
                        ? Encoding.UTF8.GetString(plain)
                        : null;
            }
            catch (FormatException)
            {
                return null;
            }
        }
    }

    public string Name => store.Get("session.name") ?? "";
    public string? FirstName => store.Get("session.first-name");

    /// <summary>What they keep on this computer is filed under it.</summary>
    public string? UserId => store.Get("session.user");

    public void Save(string token, string name, string? firstName, string userId)
    {
        store.Set("session.token", Convert.ToBase64String(box.Protect(Encoding.UTF8.GetBytes(token))));
        SaveName(name, firstName, userId);
    }

    public void SaveName(string name, string? firstName, string userId)
    {
        store.Set("session.name", name);
        store.Set("session.first-name", firstName);
        store.Set("session.user", userId);
    }

    public void Clear()
    {
        foreach (var key in new[] { "token", "name", "first-name", "user" }) store.Set($"session.{key}", null);
    }
}
