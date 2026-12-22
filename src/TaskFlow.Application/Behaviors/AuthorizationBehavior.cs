using System.Reflection;
using MediatR;
using TaskFlow.Application.Common;
using TaskFlow.Application.Rbac;

namespace TaskFlow.Application.Behaviors;

/// <summary>
/// Enforces the global capability declared by <see cref="RequiresPermissionAttribute"/> before the handler
/// runs. Requests without the attribute continue straight to the handler, so public authentication use cases
/// are unaffected. The decision is always resolved from live database state, never from token claims.
/// </summary>
public sealed class AuthorizationBehavior<TRequest, TResponse>(IPermissionService permissions)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
    where TResponse : Result
{
    private static readonly string? RequiredPermission =
        typeof(TRequest).GetCustomAttribute<RequiresPermissionAttribute>()?.PermissionCode;

    public async Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken cancellationToken)
    {
        if (RequiredPermission is null)
        {
            return await next(cancellationToken);
        }

        var decision = await permissions.EvaluateCurrentActorAsync(RequiredPermission, cancellationToken);
        if (!decision.IsAllowed)
        {
            return Result.CreateFailure<TResponse>(decision.Error!);
        }

        return await next(cancellationToken);
    }
}
