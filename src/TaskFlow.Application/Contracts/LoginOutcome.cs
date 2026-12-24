namespace TaskFlow.Application.Contracts;

/// <summary>
/// Outcome of a successful password step. Either a full session was issued (no second factor required) or a
/// short-lived challenge was issued and no session, token or cookie exists yet.
/// </summary>
public abstract record LoginOutcome;

public sealed record AuthenticatedLogin(SessionTokens Session) : LoginOutcome;

public sealed record TwoFactorChallengeIssued(
    string ChallengeToken,
    DateTimeOffset ExpiresAtUtc,
    bool EnrollmentRequired) : LoginOutcome;
