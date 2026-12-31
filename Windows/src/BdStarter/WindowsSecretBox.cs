using System.Security.Cryptography;
using System.Text;

namespace BdStarter;

/// <summary>DPAPI: only this Windows user, on this computer, can read it back.</summary>
internal sealed class WindowsSecretBox : ISecretBox
{
    // Not a secret. It keeps another program from reading it back by accident.
    private static readonly byte[] Purpose = Encoding.UTF8.GetBytes("BdStarter session");

    public byte[] Protect(byte[] plain) => ProtectedData.Protect(plain, Purpose, DataProtectionScope.CurrentUser);

    public byte[]? Unprotect(byte[] sealedBytes)
    {
        try
        {
            return ProtectedData.Unprotect(sealedBytes, Purpose, DataProtectionScope.CurrentUser);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }
}
