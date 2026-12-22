using TaskFlow.Application.Common;

namespace TaskFlow.Application.Rbac;

/// <summary>Explicit one-time operator bootstrap that assigns SuperAdmin to a named, verified account.</summary>
public interface IRbacBootstrap
{
    Task<Result> BootstrapSuperAdminAsync(string? email, CancellationToken cancellationToken);
}
