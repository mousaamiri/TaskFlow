using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Common;
using TaskFlow.Application.Contracts;

namespace TaskFlow.Application.Auth.GetCurrentUser;

public sealed class GetCurrentUserQueryHandler(ICurrentUser currentUser)
    : IQueryHandler<GetCurrentUserQuery, CurrentUserDto>
{
    public Task<Result<CurrentUserDto>> Handle(GetCurrentUserQuery request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!currentUser.IsAuthenticated || currentUser.UserId is not { } userId)
        {
            return Task.FromResult<Result<CurrentUserDto>>(
                Error.Unauthorized("auth.unauthorized", "Authentication is required."));
        }

        var result = new CurrentUserDto(
            userId,
            currentUser.UserName,
            true,
            currentUser.Roles.ToArray(),
            currentUser.Claims.ToArray());

        return Task.FromResult<Result<CurrentUserDto>>(result);
    }
}
