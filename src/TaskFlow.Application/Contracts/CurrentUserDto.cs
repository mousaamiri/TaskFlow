namespace TaskFlow.Application.Contracts;

/// <summary>Approved identity information read from the authenticated principal.</summary>
public sealed record CurrentUserDto(
    Guid UserId,
    string? UserName,
    bool IsAuthenticated,
    IReadOnlyList<string> Roles,
    IReadOnlyList<UserClaim> Claims);
