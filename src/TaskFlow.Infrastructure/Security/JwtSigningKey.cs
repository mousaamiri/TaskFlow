namespace TaskFlow.Infrastructure.Security;

internal sealed class JwtSigningKey
{
    public string Kid { get; set; } = string.Empty;
    public string Algorithm { get; set; } = "RS256";
    public string PrivateKeyPem { get; set; } = string.Empty;
    public string PublicKeyPem { get; set; } = string.Empty;
    public bool IsActive { get; set; }
}
