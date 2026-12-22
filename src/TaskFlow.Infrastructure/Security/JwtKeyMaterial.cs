using System.Security.Cryptography;
using Microsoft.IdentityModel.Tokens;

namespace TaskFlow.Infrastructure.Security;

internal static class JwtKeyMaterial
{
    internal static string NormalizePem(string pem) => pem.Replace("\\n", "\n");

    public static RsaSecurityKey CreateSigningKey(JwtSigningKey key) =>
        CreateKey(key.PrivateKeyPem, key.Kid, includePrivateParameters: true);

    public static RsaSecurityKey CreateValidationKey(JwtSigningKey key) =>
        CreateKey(key.PublicKeyPem, key.Kid, includePrivateParameters: false);

    private static RsaSecurityKey CreateKey(string pem, string kid, bool includePrivateParameters)
    {
        using var rsa = RSA.Create();
        rsa.ImportFromPem(NormalizePem(pem));
        var parameters = rsa.ExportParameters(includePrivateParameters);
        return new RsaSecurityKey(parameters) { KeyId = kid };
    }
}
