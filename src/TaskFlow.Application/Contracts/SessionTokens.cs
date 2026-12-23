namespace TaskFlow.Application.Contracts;

/// <summary>
/// The result of a successful login or refresh. The access token is returned to the client; the raw
/// refresh token is delivered only through an HttpOnly cookie and must never be serialized to JSON or logs.
/// </summary>
public sealed record SessionTokens(
    AccessToken AccessToken,
    string RefreshToken,
    DateTimeOffset RefreshExpiresAtUtc)
{
    public override string ToString() =>
        $"SessionTokens {{ AccessToken = {AccessToken}, RefreshToken = [redacted], RefreshExpiresAtUtc = {RefreshExpiresAtUtc:O} }}";
}
