using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using TaskFlow.Application.Common.Security;

namespace TaskFlow.Infrastructure.Security;

internal sealed class JwtOptionsValidator : IValidateOptions<JwtOptions>
{
    public ValidateOptionsResult Validate(string? name, JwtOptions options)
    {
        var failures = new List<string>();

        if (string.IsNullOrWhiteSpace(options.Issuer))
        {
            failures.Add("Jwt:Issuer must be configured.");
        }
        if (string.IsNullOrWhiteSpace(options.Audience))
        {
            failures.Add("Jwt:Audience must be configured.");
        }
        if (options.AccessTokenLifetimeSeconds is <= 0 or > 600)
        {
            failures.Add("Jwt:AccessTokenLifetimeSeconds must be between 1 and 600 seconds.");
        }
        if (options.ClockSkewSeconds is < 0 or > 60)
        {
            failures.Add("Jwt:ClockSkewSeconds must be between 0 and 60 seconds.");
        }
        if (options.MapInboundClaims)
        {
            failures.Add("Jwt:MapInboundClaims must be false for the current claim policy.");
        }
        if (!string.Equals(options.NameClaimType, CustomClaimTypes.Name, StringComparison.Ordinal))
        {
            failures.Add($"Jwt:NameClaimType must be '{CustomClaimTypes.Name}' for the current claim policy.");
        }
        if (!string.Equals(options.RoleClaimType, CustomClaimTypes.Role, StringComparison.Ordinal))
        {
            failures.Add($"Jwt:RoleClaimType must be '{CustomClaimTypes.Role}' for the current claim policy.");
        }
        if (options.IncludeErrorDetails)
        {
            failures.Add("Jwt:IncludeErrorDetails must be false to avoid exposing validation details.");
        }
        if (options.SigningKeys is null or { Count: 0 })
        {
            failures.Add("Jwt:SigningKeys must contain at least one key.");
            return ValidateOptionsResult.Fail(failures);
        }

        var seenKids = new HashSet<string>(StringComparer.Ordinal);
        var activeKeys = new List<JwtSigningKey>();
        foreach (var key in options.SigningKeys)
        {
            var kid = key.Kid;
            if (string.IsNullOrWhiteSpace(kid))
            {
                failures.Add("Jwt:SigningKeys entries must define a non-empty Kid.");
            }
            else if (!seenKids.Add(kid))
            {
                failures.Add($"Jwt:SigningKeys contains a duplicate Kid '{kid}'.");
            }

            if (!string.Equals(key.Algorithm, SecurityAlgorithms.RsaSha256, StringComparison.Ordinal))
            {
                failures.Add($"Jwt:SigningKeys entry '{kid}' must use algorithm '{SecurityAlgorithms.RsaSha256}'.");
            }

            var publicKeyValid = ValidateKey(key.PublicKeyPem, includePrivateParameters: false, kid, "public", failures);

            if (key.IsActive)
            {
                activeKeys.Add(key);
                var privateKeyValid = ValidateKey(key.PrivateKeyPem, includePrivateParameters: true, kid, "private", failures);
                if (publicKeyValid && privateKeyValid && !KeysMatch(key.PrivateKeyPem, key.PublicKeyPem))
                {
                    failures.Add($"Jwt:SigningKeys entry '{kid}' public key does not match the private key.");
                }
            }
        }

        if (activeKeys.Count != 1)
        {
            failures.Add("Jwt:SigningKeys must define exactly one active signing key.");
        }
        else if (!string.Equals(activeKeys[0].Kid, options.ActiveKeyId, StringComparison.Ordinal))
        {
            failures.Add("Jwt:ActiveKeyId must match the active signing key's Kid.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static bool ValidateKey(string pem, bool includePrivateParameters, string kid, string kind,
        List<string> failures)
    {
        if (!TryImportKey(pem, out var rsa))
        {
            failures.Add($"Jwt:SigningKeys entry '{kid}' has an invalid {kind} key.");
            return false;
        }

        using (rsa)
        {
            if (!TryExportParameters(rsa, includePrivateParameters, out _))
            {
                failures.Add($"Jwt:SigningKeys entry '{kid}' has an invalid {kind} key.");
                return false;
            }
            if (rsa.KeySize < 2048)
            {
                failures.Add($"Jwt:SigningKeys entry '{kid}' {kind} key must be at least 2048 bits.");
            }
            if (!includePrivateParameters && TryExportParameters(rsa, includePrivateParameters: true, out _))
            {
                failures.Add($"Jwt:SigningKeys entry '{kid}' public key must not contain private key material.");
                return false;
            }
        }

        return true;
    }

    private static bool KeysMatch(string privatePem, string publicPem)
    {
        if (!TryImportKey(privatePem, out var privateRsa))
        {
            return false;
        }

        using (privateRsa)
        {
            if (!TryImportKey(publicPem, out var publicRsa))
            {
                return false;
            }

            using (publicRsa)
            {
                if (!TryExportParameters(privateRsa, includePrivateParameters: true, out var privateParameters)
                    || !TryExportParameters(publicRsa, includePrivateParameters: false, out var publicParameters))
                {
                    return false;
                }

                return privateParameters.Modulus is not null
                    && publicParameters.Modulus is not null
                    && privateParameters.Exponent is not null
                    && publicParameters.Exponent is not null
                    && privateParameters.Modulus.AsSpan().SequenceEqual(publicParameters.Modulus)
                    && privateParameters.Exponent.AsSpan().SequenceEqual(publicParameters.Exponent);
            }
        }
    }

    private static bool TryImportKey(string pem, out RSA rsa)
    {
        rsa = RSA.Create();
        if (string.IsNullOrWhiteSpace(pem))
        {
            rsa.Dispose();
            return false;
        }
        try
        {
            rsa.ImportFromPem(JwtKeyMaterial.NormalizePem(pem));
            return true;
        }
        catch (Exception ex) when (ex is CryptographicException or ArgumentException or FormatException)
        {
            rsa.Dispose();
            return false;
        }
    }

    private static bool TryExportParameters(RSA rsa, bool includePrivateParameters, out RSAParameters parameters)
    {
        parameters = default;
        try
        {
            parameters = rsa.ExportParameters(includePrivateParameters);
            return true;
        }
        catch (Exception ex) when (ex is CryptographicException or ArgumentException)
        {
            return false;
        }
    }
}
