using System.Buffers.Text;
using System.Security.Cryptography;

namespace TaskFlow.Infrastructure.Security;

/// <summary>
/// Creates opaque refresh tokens (32 CSPRNG bytes, base64url) and their SHA-256 digest. Only the digest is
/// ever persisted; the raw token exists only in the HttpOnly cookie.
/// </summary>
internal static class RefreshTokenHasher
{
    public const int TokenByteLength = 32;

    public static string CreateRawToken() =>
        Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(TokenByteLength));

    public static bool TryHash(string? rawToken, out byte[] hash)
    {
        hash = [];
        if (string.IsNullOrEmpty(rawToken))
        {
            return false;
        }

        byte[] decoded;
        try
        {
            decoded = Base64Url.DecodeFromChars(rawToken);
        }
        catch (FormatException)
        {
            return false;
        }

        if (decoded.Length != TokenByteLength)
        {
            return false;
        }

        hash = SHA256.HashData(decoded);
        return true;
    }
}
