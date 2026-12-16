using System.Security.Cryptography;
using System.Text;

namespace Cue.Windows;

/// <summary>Encrypts small secrets (an API key) so only this Windows user on this PC can read them.</summary>
public static class Secrets
{
    private static readonly byte[] Entropy = "Cue/judge-key/v1"u8.ToArray();

    public static string Protect(string secret)
    {
        if (string.IsNullOrEmpty(secret)) return "";
        var bytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(secret), Entropy, DataProtectionScope.CurrentUser);
        return Convert.ToBase64String(bytes);
    }

    /// <summary>The secret, or "" if it is missing or was encrypted by another user or PC.</summary>
    public static string Unprotect(string protectedSecret)
    {
        if (string.IsNullOrEmpty(protectedSecret)) return "";
        try
        {
            var bytes = ProtectedData.Unprotect(Convert.FromBase64String(protectedSecret), Entropy, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(bytes);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            return "";
        }
    }
}
