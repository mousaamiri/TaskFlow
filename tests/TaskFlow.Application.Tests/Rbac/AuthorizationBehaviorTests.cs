using MediatR;
using Moq;
using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Behaviors;
using TaskFlow.Application.Common;
using TaskFlow.Application.Projects.Commands.CreateProject;
using TaskFlow.Application.Rbac;
using TaskFlow.Application.Rbac.Queries;

namespace TaskFlow.Application.Tests.Rbac;

public class AuthorizationBehaviorTests
{
    private readonly Mock<IPermissionService> _permissions = new(MockBehavior.Strict);

    private AuthorizationBehavior<TRequest, TResponse> CreateSut<TRequest, TResponse>()
        where TRequest : IRequest<TResponse>
        where TResponse : Result =>
        new(_permissions.Object);

    [Fact]
    public async Task Handle_returns_the_denied_error_and_never_calls_the_handler()
    {
        _permissions
            .Setup(service => service.EvaluateCurrentActorAsync(
                PermissionCodes.ProjectsCreate, It.IsAny<CancellationToken>()))
            .ReturnsAsync(PermissionDecision.Denied(
                Error.Forbidden("permission.denied", "You do not have permission.")));
        var handlerCalled = false;

        var response = await CreateSut<CreateProjectCommand, Result<Guid>>().Handle(
            new CreateProjectCommand("A", null),
            _ =>
            {
                handlerCalled = true;
                return Task.FromResult<Result<Guid>>(Guid.NewGuid());
            },
            CancellationToken.None);

        Assert.False(response.IsSuccess);
        Assert.Equal(ErrorType.Forbidden, response.Error!.Type);
        Assert.Equal("permission.denied", response.Error.Code);
        Assert.False(handlerCalled);
    }

    [Fact]
    public async Task Handle_propagates_unauthorized_decisions()
    {
        _permissions
            .Setup(service => service.EvaluateCurrentActorAsync(
                PermissionCodes.ProjectsCreate, It.IsAny<CancellationToken>()))
            .ReturnsAsync(PermissionDecision.Denied(
                Error.Unauthorized("auth.unauthorized", "Authentication is required.")));

        var response = await CreateSut<CreateProjectCommand, Result<Guid>>().Handle(
            new CreateProjectCommand("A", null),
            _ => Task.FromResult<Result<Guid>>(Guid.NewGuid()),
            CancellationToken.None);

        Assert.False(response.IsSuccess);
        Assert.Equal(ErrorType.Unauthorized, response.Error!.Type);
    }

    [Fact]
    public async Task Handle_calls_the_handler_when_allowed()
    {
        _permissions
            .Setup(service => service.EvaluateCurrentActorAsync(
                PermissionCodes.ProjectsCreate, It.IsAny<CancellationToken>()))
            .ReturnsAsync(PermissionDecision.Allowed());
        var id = Guid.NewGuid();

        var response = await CreateSut<CreateProjectCommand, Result<Guid>>().Handle(
            new CreateProjectCommand("A", null),
            _ => Task.FromResult<Result<Guid>>(id),
            CancellationToken.None);

        Assert.True(response.IsSuccess);
        Assert.Equal(id, response.Value);
    }

    [Fact]
    public async Task Handle_skips_permission_checks_for_requests_without_the_attribute()
    {
        var response = await CreateSut<GetCurrentUserPermissionsQuery, Result<IReadOnlyList<string>>>().Handle(
            new GetCurrentUserPermissionsQuery(),
            _ => Task.FromResult(Result<IReadOnlyList<string>>.Success(["Projects.Read"])),
            CancellationToken.None);

        Assert.True(response.IsSuccess);
        Assert.Equal(["Projects.Read"], response.Value);
        _permissions.Verify(
            service => service.EvaluateCurrentActorAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }
}
