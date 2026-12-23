using System.Security.Cryptography;
using System.Text;

namespace HordeTray.Settings;

/// <summary>
/// Keeps the Horde access token encrypted for the current Windows user (DPAPI).
/// The server address is part of the encryption, so a token can only be read back for the server it was saved for.
/// </summary>
public sealed class TokenStore(string path)
{
    /// <summary>Returns the token saved for this server, or null.</summary>
    public string? Load(Uri server)
    {
        try
        {
            byte[] clear = ProtectedData.Unprotect(File.ReadAllBytes(path), Entropy(server), DataProtectionScope.CurrentUser);
            string token = Encoding.UTF8.GetString(clear);
            CryptographicOperations.ZeroMemory(clear);
            return token;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            // Missing file, another server, another Windows user or a damaged file: all mean "no token".
            return null;
        }
    }

    public void Save(Uri server, string token)
    {
        byte[] clear = Encoding.UTF8.GetBytes(Normalize(token));
        byte[] encrypted = ProtectedData.Protect(clear, Entropy(server), DataProtectionScope.CurrentUser);
        CryptographicOperations.ZeroMemory(clear);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, encrypted);
    }

    public void Clear() => File.Delete(path);

    /// <summary>Accepts what people paste: surrounding spaces and an optional "Bearer " prefix.</summary>
    /// <exception cref="FormatException">The text cannot be a token.</exception>
    public static string Normalize(string token)
    {
        token = token.Trim();
        if (token.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            token = token[7..].Trim();
        }
        if (token.Length == 0 || token.Any(c => c is <= ' ' or > '~'))
        {
            throw new FormatException("This does not look like a token.");
        }
        return token;
    }

    private static byte[] Entropy(Uri server) =>
        Encoding.UTF8.GetBytes("HordeTray|" + server.GetLeftPart(UriPartial.Authority).ToLowerInvariant());
}
