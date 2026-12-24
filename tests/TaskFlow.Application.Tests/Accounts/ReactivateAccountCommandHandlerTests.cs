using Moq;
using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Accounts;
using TaskFlow.Application.Audit;
using TaskFlow.Application.Common;
using TaskFlow.Application.Rbac;

namespace TaskFlow.Application.Tests.Accounts;

public sealed class ReactivateAccountCommandHandlerTests
{
    private readonly Mock<IRbacStore> _store = new(MockBehavior.Strict);
    private readonly Mock<IPermissionService> _permissions = new(MockBehavior.Strict);
    private readonly Mock<IPrivilegedAssurance> _assurance = new(MockBehavior.Strict);
    private readonly Mock<ICurrentUser> _currentUser = new(MockBehavior.Strict);
    private readonly Mock<IAccountStatusService> _status = new(MockBehavior.Strict);
    private readonly Mock<IAuditLogWriter> _audit = new(MockBehavior.Strict);

    private ReactivateAccountCommandHandler CreateSut() =>
        new(_store.Object, _permissions.Object, _assurance.Object, _currentUser.Object, _status.Object, _audit.Object);

    private static RoleInfo Role(string name) =>
        new(RbacCatalog.Roles.Single(role => role.Name == name).Id, name, RbacCatalog.IsPrivilegedRole(name));

    private void Authenticate(Guid actorId)
    {
        _currentUser.SetupGet(user => user.IsAuthenticated).Returns(true);
        _currentUser.SetupGet(user => user.UserId).Returns(actorId);
    }

    [Fact]
    public async Task Handle_returns_unauthorized_when_the_actor_is_not_authenticated()
    {
        _currentUser.SetupGet(user => user.IsAuthenticated).Returns(false);

        var result = await CreateSut().Handle(new ReactivateAccountCommand(Guid.NewGuid()), CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorType.Unauthorized, result.Error!.Type);
        Assert.Equal("auth.unauthorized", result.Error.Code);
    }

    [Fact]
    public async Task Handle_forbids_reactivating_the_actor_own_account()
    {
        var actorId = Guid.NewGuid();
        Authenticate(actorId);
        _audit.Setup(a => a.TryWriteIndependentAsync(
                It.Is<AuditEvent>(e => e.Action == AuditActions.SensitiveDenial && e.Outcome == AuditOutcomes.Denied),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var result = await CreateSut().Handle(new ReactivateAccountCommand(actorId), CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorType.Forbidden, result.Error!.Type);
        Assert.Equal("account.self_operation", result.Error.Code);
        _audit.Verify(
            a => a.TryWriteIndependentAsync(
                It.Is<AuditEvent>(e => e.Action == AuditActions.SensitiveDenial && e.Outcome == AuditOutcomes.Denied),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Handle_returns_not_found_when_the_target_does_not_exist()
    {
        var actorId = Guid.NewGuid();
        var targetId = Guid.NewGuid();
        Authenticate(actorId);
        _store.Setup(store => store.FindUserAsync(targetId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((UserAccountInfo?)null);

        var result = await CreateSut().Handle(new ReactivateAccountCommand(targetId), CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorType.NotFound, result.Error!.Type);
        Assert.Equal("user.not_found", result.Error.Code);
    }

    [Fact]
    public async Task Handle_hides_a_privileged_target_from_an_admin_actor()
    {
        var actorId = Guid.NewGuid();
        var targetId = Guid.NewGuid();
        Authenticate(actorId);
        _store.Setup(store => store.FindUserAsync(targetId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new UserAccountInfo(targetId, false, true));
        _store.Setup(store => store.GetUserRolesAsync(actorId, It.IsAny<CancellationToken>()))
            .ReturnsAsync([Role(RbacCatalog.Admin)]);
        _store.Setup(store => store.GetUserRolesAsync(targetId, It.IsAny<CancellationToken>()))
            .ReturnsAsync([Role(RbacCatalog.SuperAdmin)]);

        var result = await CreateSut().Handle(new ReactivateAccountCommand(targetId), CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorType.NotFound, result.Error!.Type);
        Assert.Equal("user.not_found", result.Error.Code);
    }

    [Fact]
    public async Task Handle_requires_step_up_for_a_privileged_target()
    {
        var actorId = Guid.NewGuid();
        var targetId = Guid.NewGuid();
        Authenticate(actorId);
        _store.Setup(store => store.FindUserAsync(targetId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new UserAccountInfo(targetId, false, true));
        _store.Setup(store => store.GetUserRolesAsync(actorId, It.IsAny<CancellationToken>()))
            .ReturnsAsync([Role(RbacCatalog.SuperAdmin)]);
        _store.Setup(store => store.GetUserRolesAsync(targetId, It.IsAny<CancellationToken>()))
            .ReturnsAsync([Role(RbacCatalog.Admin)]);
        _assurance.Setup(service => service.HasVerifiedStepUpAsync(actorId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        _audit.Setup(a => a.TryWriteIndependentAsync(
                It.Is<AuditEvent>(e => e.Action == AuditActions.SensitiveDenial && e.Outcome == AuditOutcomes.Denied),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var result = await CreateSut().Handle(new ReactivateAccountCommand(targetId), CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorType.Forbidden, result.Error!.Type);
        Assert.Equal("privileged.step_up_required", result.Error.Code);
        _audit.Verify(
            a => a.TryWriteIndependentAsync(
                It.Is<AuditEvent>(e => e.Action == AuditActions.SensitiveDenial && e.Outcome == AuditOutcomes.Denied),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Handle_reactivates_an_ordinary_target_and_records_the_actor()
    {
        var actorId = Guid.NewGuid();
        var targetId = Guid.NewGuid();
        Authenticate(actorId);
        _store.Setup(store => store.FindUserAsync(targetId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new UserAccountInfo(targetId, false, true));
        _store.Setup(store => store.GetUserRolesAsync(actorId, It.IsAny<CancellationToken>()))
            .ReturnsAsync([Role(RbacCatalog.Admin)]);
        _store.Setup(store => store.GetUserRolesAsync(targetId, It.IsAny<CancellationToken>()))
            .ReturnsAsync([Role(RbacCatalog.Viewer)]);
        _status.Setup(service => service.SetActiveAsync(targetId, true, It.IsAny<CancellationToken>(), actorId))
            .ReturnsAsync(Result.Success());

        var result = await CreateSut().Handle(new ReactivateAccountCommand(targetId), CancellationToken.None);

        Assert.True(result.IsSuccess);
        _status.Verify(
            service => service.SetActiveAsync(targetId, true, It.IsAny<CancellationToken>(), actorId),
            Times.Once);
    }

    [Fact]
    public async Task Handle_reactivates_a_privileged_target_after_verified_step_up()
    {
        var actorId = Guid.NewGuid();
        var targetId = Guid.NewGuid();
        Authenticate(actorId);
        _store.Setup(store => store.FindUserAsync(targetId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new UserAccountInfo(targetId, false, true));
        _store.Setup(store => store.GetUserRolesAsync(actorId, It.IsAny<CancellationToken>()))
            .ReturnsAsync([Role(RbacCatalog.SuperAdmin)]);
        _store.Setup(store => store.GetUserRolesAsync(targetId, It.IsAny<CancellationToken>()))
            .ReturnsAsync([Role(RbacCatalog.Admin)]);
        _assurance.Setup(service => service.HasVerifiedStepUpAsync(actorId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        _status.Setup(service => service.SetActiveAsync(targetId, true, It.IsAny<CancellationToken>(), actorId))
            .ReturnsAsync(Result.Success());

        var result = await CreateSut().Handle(new ReactivateAccountCommand(targetId), CancellationToken.None);

        Assert.True(result.IsSuccess);
        _assurance.Verify(
            service => service.HasVerifiedStepUpAsync(actorId, It.IsAny<CancellationToken>()),
            Times.Once);
    }
}
