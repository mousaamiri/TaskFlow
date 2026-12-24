using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Audit;
using TaskFlow.Application.Common;
using TaskFlow.Application.Rbac;
using TaskFlow.Infrastructure.Identity;
using TaskFlow.Infrastructure.Persistence;

namespace TaskFlow.Infrastructure.Rbac;

/// <summary>
/// Explicit, controlled one-time operator bootstrap that grants the SuperAdmin role to a named, verified,
/// existing account. It never selects an account automatically, never sets a password and refuses to run
/// once any SuperAdmin exists. A transaction-scoped application lock protects against concurrent bootstrap.
/// </summary>
internal sealed class RbacBootstrap(
    TaskFlowDbContext db,
    UserManager<ApplicationUser> users,
    IAccessVersionService accessVersions,
    IAuditLogWriter audit,
    ICurrentUser currentUser) : IRbacBootstrap
{
    public async Task<Result> BootstrapSuperAdminAsync(string? email, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return Error.Validation("bootstrap.email.required", "An existing verified account email is required.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await RbacSqlLocks.AcquireAsync(db, "TaskFlow:SuperAdmin", cancellationToken);

        var normalizedSuperAdmin = RbacCatalog.SuperAdmin.ToUpperInvariant();
        var initialized = await (
            from userRole in db.UserRoles
            join role in db.Roles on userRole.RoleId equals role.Id
            where role.NormalizedName == normalizedSuperAdmin
            select userRole.UserId
        ).AnyAsync(cancellationToken);
        if (initialized)
        {
            return Error.Conflict(
                "bootstrap.already_initialized",
                "A SuperAdmin already exists; the one-time bootstrap is closed.");
        }

        var user = await users.FindByEmailAsync(email.Trim());
        if (user is null)
        {
            return Error.NotFound("bootstrap.user_not_found", "No account exists for that email.");
        }

        if (!user.IsActive || !user.EmailConfirmed)
        {
            return Error.Validation(
                "bootstrap.user_not_verified",
                "The account must be active and email-confirmed before bootstrap.");
        }

        var result = await users.AddToRoleAsync(user, RbacCatalog.SuperAdmin);
        if (!result.Succeeded)
        {
            return Error.Conflict("bootstrap.failed", "The SuperAdmin role could not be assigned.");
        }

        await accessVersions.IncrementAsync(user.Id, cancellationToken);
        audit.Add(new AuditEvent(
            currentUser.UserId,
            AuditActions.RoleAssigned,
            AuditResourceTypes.User,
            user.Id.ToString(),
            AuditOutcomes.Success));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success();
    }
}
