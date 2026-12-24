using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Common.Security;
using TaskFlow.Application.Rbac;
using TaskFlow.Infrastructure.Persistence;

namespace TaskFlow.Infrastructure.Identity;

/// <summary>
/// Production step-up assurance. A privileged operation is allowed only when the current request carries a
/// session (<c>sid</c>) that was created by completing a second-factor challenge for the same actor, and the
/// account is still active, email-confirmed and has 2FA enabled. Missing context never throws.
/// </summary>
internal sealed class SessionTwoFactorAssurance(
    TaskFlowDbContext db,
    IHttpContextAccessor httpContextAccessor,
    TimeProvider timeProvider) : IPrivilegedAssurance
{
    public async Task<bool> HasVerifiedStepUpAsync(Guid actorId, CancellationToken cancellationToken)
    {
        var principal = httpContextAccessor.HttpContext?.User;
        if (principal?.Identity?.IsAuthenticated != true)
        {
            return false;
        }

        var subject = principal.FindFirst(CustomClaimTypes.Subject)?.Value;
        if (!Guid.TryParse(subject, out var subjectId) || subjectId != actorId)
        {
            return false;
        }

        if (!SessionIdClaimValidator.TryRead(principal, out var sessionId))
        {
            return false;
        }

        var now = timeProvider.GetUtcNow();
        return await (
            from session in db.RefreshSessions.AsNoTracking()
            join user in db.Users.AsNoTracking() on session.UserId equals user.Id
            where session.Id == sessionId
                && session.UserId == actorId
                && session.RevokedAtUtc == null
                && session.ExpiresAtUtc > now
                && session.TwoFactorVerifiedAtLogin
                && user.IsActive
                && user.EmailConfirmed
                && user.TwoFactorEnabled
            select 1
        ).AnyAsync(cancellationToken);
    }
}
