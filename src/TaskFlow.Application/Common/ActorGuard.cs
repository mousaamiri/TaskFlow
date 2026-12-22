using TaskFlow.Application.Abstractions;

namespace TaskFlow.Application.Common;

/// <summary>
/// Resolves the acting user only from the validated principal (<see cref="ICurrentUser"/>). Route and
/// body ids are never treated as identity; a missing or invalid identity is denied.
/// </summary>
internal static class ActorGuard
{
    internal static bool TryGetActor(ICurrentUser currentUser, out Guid actorId, out Error error)
    {
        if (!currentUser.IsAuthenticated || currentUser.UserId is not { } id || id == Guid.Empty)
        {
            actorId = Guid.Empty;
            error = Error.Unauthorized("auth.unauthorized", "Authentication is required.");
            return false;
        }

        actorId = id;
        error = null!;
        return true;
    }
}
