namespace TaskFlow.Application.Contracts;

public sealed record AccessToken(string Token, DateTimeOffset ExpiresAtUtc)
{
    public override string ToString() =>
        $"AccessToken {{ Token = [redacted], ExpiresAtUtc = {ExpiresAtUtc:O} }}";
}
