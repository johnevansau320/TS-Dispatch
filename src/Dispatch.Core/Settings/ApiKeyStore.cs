using System.Security.Cryptography;
using System.Text;

namespace Dispatch.Core.Settings;

/// <summary>Encrypts the Anthropic API key with DPAPI (current user) for storage in settings.</summary>
public static class ApiKeyStore
{
    public static string Protect(string key)
    {
        var bytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(key), null, DataProtectionScope.CurrentUser);
        return Convert.ToBase64String(bytes);
    }

    public static string? Unprotect(string protectedBase64)
    {
        try
        {
            var bytes = ProtectedData.Unprotect(Convert.FromBase64String(protectedBase64), null, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(bytes);
        }
        catch (Exception)
        {
            return null;
        }
    }
}
