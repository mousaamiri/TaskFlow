using Moq;
using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Authorization;
using TaskFlow.Application.Common;
using TaskFlow.Application.Projects.Members.Commands.AddProjectMember;
using TaskFlow.Application.Projects.Members.Commands.ChangeProjectMemberRole;
using TaskFlow.Application.Projects.Members.Commands.DeactivateProjectMember;
using TaskFlow.Application.Rbac;
using TaskFlow.Domain.Projects;

namespace TaskFlow.Application.Tests.Projects.Members;

public class ProjectMemberCommandHandlerTests
{
    private static readonly DateTimeOffset Now = new(2025, 5, 6, 7, 8, 9, TimeSpan.Zero);
    private static readonly byte[] Version = [1, 2, 3];
    private static readonly Guid ActorId = Guid.NewGuid();
    private static readonly Guid TargetId = Guid.NewGuid();
    private static readonly Guid ProjectId = Guid.NewGuid();

    private readonly Mock<IProjectMemberRepository> _members = new(MockBehavior.Strict);
    private readonly Mock<IResourceAccess> _resourceAccess = new(MockBehavior.Strict);
    private readonly Mock<ICurrentUser> _currentUser = new(MockBehavior.Strict);
    private readonly Mock<IRbacStore> _rbacStore = new(MockBehavior.Strict);
    private readonly Mock<IUnitOfWork> _unitOfWork = new(MockBehavior.Strict);
    private readonly Mock<IDatabaseLock> _databaseLock = new(MockBehavior.Strict);
    private readonly Mock<IAccessVersionService> _accessVersions = new(MockBehavior.Strict);
    private readonly Mock<TimeProvider> _timeProvider = new(MockBehavior.Strict);

    public ProjectMemberCommandHandlerTests()
    {
        _currentUser.SetupGet(user => user.IsAuthenticated).Returns(true);
        _currentUser.SetupGet(user => user.UserId).Returns(ActorId);
        _unitOfWork
            .Setup(unitOfWork => unitOfWork.BeginTransactionAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _databaseLock
            .Setup(lockService => lockService.AcquireAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _timeProvider.Setup(provider => provider.GetUtcNow()).Returns(Now);
    }

    private AddProjectMemberCommandHandler AddSut() => new(
        _members.Object,
        _resourceAccess.Object,
        _currentUser.Object,
        _rbacStore.Object,
        _unitOfWork.Object,
        _databaseLock.Object,
        _accessVersions.Object,
        _timeProvider.Object);

    private ChangeProjectMemberRoleCommandHandler ChangeRoleSut() => new(
        _members.Object,
        _resourceAccess.Object,
        _currentUser.Object,
        _unitOfWork.Object,
        _databaseLock.Object,
        _accessVersions.Object);

    private DeactivateProjectMemberCommandHandler DeactivateSut() => new(
        _members.Object,
        _resourceAccess.Object,
        _currentUser.Object,
        _unitOfWork.Object,
        _databaseLock.Object,
        _accessVersions.Object);

    private void AllowManager()
    {
        _members
            .Setup(members => members.FindAsync(ProjectId, ActorId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ProjectMember.Create(ProjectId, ActorId, ProjectResponsibility.ProjectManager, Now));
        _resourceAccess
            .Setup(access => access.AuthorizeAsync(It.IsAny<ResourceAccessRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ResourceAccessDecision.Allowed());
    }

    private void DenyManager(Error error)
    {
        _members
            .Setup(members => members.FindAsync(ProjectId, ActorId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ProjectMember.Create(ProjectId, ActorId, ProjectResponsibility.Employee, Now));
        _resourceAccess
            .Setup(access => access.AuthorizeAsync(It.IsAny<ResourceAccessRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ResourceAccessDecision.Denied(error));
    }

    private ProjectMember SetupInactiveMember()
    {
        AllowManager();
        var member = ProjectMember.Create(ProjectId, TargetId, ProjectResponsibility.Employee, Now);
        member.Deactivate();
        typeof(ProjectMember).GetProperty(nameof(ProjectMember.RowVersion))!.SetValue(member, Version);
        _rbacStore.Setup(store => store.FindUserAsync(TargetId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new UserAccountInfo(TargetId, IsActive: true, IsEmailConfirmed: true));
        _members.Setup(members => members.FindAsync(ProjectId, TargetId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(member);
        return member;
    }

    [Fact]
    public async Task AddMember_adds_a_new_active_member()
    {
        AllowManager();
        _rbacStore
            .Setup(store => store.FindUserAsync(TargetId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new UserAccountInfo(TargetId, IsActive: true, IsEmailConfirmed: true));
        _members
            .Setup(members => members.FindAsync(ProjectId, TargetId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((ProjectMember?)null);
        ProjectMember? added = null;
        _members
            .Setup(members => members.Add(It.IsAny<ProjectMember>()))
            .Callback<ProjectMember>(member => added = member);
        _accessVersions
            .Setup(accessVersions => accessVersions.IncrementAsync(TargetId, It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var result = await AddSut().Handle(
            new AddProjectMemberCommand(ProjectId, TargetId, "Employee"),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(TargetId, result.Value);
        var member = Assert.IsType<ProjectMember>(added);
        Assert.Equal(ProjectResponsibility.Employee, member.Responsibility);
        Assert.True(member.IsActive);
        _accessVersions.Verify(
            accessVersions => accessVersions.IncrementAsync(TargetId, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task AddMember_reactivates_an_inactive_membership_instead_of_adding_a_second_row()
    {
        var inactive = SetupInactiveMember();
        _accessVersions
            .Setup(accessVersions => accessVersions.IncrementAsync(TargetId, It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var result = await AddSut().Handle(
            new AddProjectMemberCommand(ProjectId, TargetId, "TeamLeader", Version),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.True(inactive.IsActive);
        Assert.Equal(ProjectResponsibility.TeamLeader, inactive.Responsibility);
        _members.Verify(members => members.Add(It.IsAny<ProjectMember>()), Times.Never);
        _accessVersions.Verify(
            accessVersions => accessVersions.IncrementAsync(TargetId, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task AddMember_requires_if_match_for_reactivation()
    {
        var inactive = SetupInactiveMember();
        var result = await AddSut().Handle(new AddProjectMemberCommand(ProjectId, TargetId, "TeamLeader"), CancellationToken.None);

        Assert.Equal(ErrorType.PreconditionRequired, result.Error!.Type);
        Assert.Equal("member.if_match.required", result.Error.Code);
        Assert.False(inactive.IsActive);
    }

    [Fact]
    public async Task AddMember_rejects_stale_version_for_reactivation()
    {
        var inactive = SetupInactiveMember();
        var result = await AddSut().Handle(new AddProjectMemberCommand(ProjectId, TargetId, "TeamLeader", [9]), CancellationToken.None);

        Assert.Equal(ErrorType.PreconditionFailed, result.Error!.Type);
        Assert.Equal("member.version_mismatch", result.Error.Code);
        Assert.False(inactive.IsActive);
    }

    [Fact]
    public void AddMember_exposes_member_concurrency_error()
    {
        var command = new AddProjectMemberCommand(ProjectId, TargetId, "Employee");

        Assert.Equal("member.version_mismatch", command.ConcurrencyError.Code);
    }

    [Fact]
    public async Task AddMember_rejects_an_already_active_member_with_conflict()
    {
        AllowManager();
        _rbacStore
            .Setup(store => store.FindUserAsync(TargetId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new UserAccountInfo(TargetId, IsActive: true, IsEmailConfirmed: true));
        _members
            .Setup(members => members.FindAsync(ProjectId, TargetId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ProjectMember.Create(ProjectId, TargetId, ProjectResponsibility.Employee, Now));

        var result = await AddSut().Handle(
            new AddProjectMemberCommand(ProjectId, TargetId, "Employee"),
            CancellationToken.None);

        Assert.Equal(ErrorType.Conflict, result.Error!.Type);
        Assert.Equal("member.already_active", result.Error.Code);
        _members.Verify(members => members.Add(It.IsAny<ProjectMember>()), Times.Never);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public async Task AddMember_rejects_an_ineligible_user(bool isActive, bool isEmailConfirmed)
    {
        AllowManager();
        _rbacStore
            .Setup(store => store.FindUserAsync(TargetId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new UserAccountInfo(TargetId, isActive, isEmailConfirmed));

        var result = await AddSut().Handle(
            new AddProjectMemberCommand(ProjectId, TargetId, "Employee"),
            CancellationToken.None);

        Assert.Equal(ErrorType.Conflict, result.Error!.Type);
        Assert.Equal("user.ineligible", result.Error.Code);
        _members.Verify(members => members.Add(It.IsAny<ProjectMember>()), Times.Never);
    }

    [Fact]
    public async Task AddMember_reports_an_unknown_user_as_not_found()
    {
        AllowManager();
        _rbacStore
            .Setup(store => store.FindUserAsync(TargetId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((UserAccountInfo?)null);

        var result = await AddSut().Handle(
            new AddProjectMemberCommand(ProjectId, TargetId, "Employee"),
            CancellationToken.None);

        Assert.Equal(ErrorType.NotFound, result.Error!.Type);
        Assert.Equal("user.not_found", result.Error.Code);
    }

    [Fact]
    public async Task AddMember_rejects_an_invalid_responsibility()
    {
        var result = await AddSut().Handle(
            new AddProjectMemberCommand(ProjectId, TargetId, "Owner"),
            CancellationToken.None);

        Assert.Equal(ErrorType.Validation, result.Error!.Type);
        Assert.Equal("member.responsibility.invalid", result.Error.Code);
        _members.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task AddMember_rejects_a_non_manager_before_reading_the_target_user()
    {
        DenyManager(Error.Forbidden("resource.forbidden", "forbidden"));

        var result = await AddSut().Handle(
            new AddProjectMemberCommand(ProjectId, TargetId, "Employee"),
            CancellationToken.None);

        Assert.Equal(ErrorType.Forbidden, result.Error!.Type);
        _rbacStore.Verify(store => store.FindUserAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ChangeRole_requires_if_match_before_reading_membership()
    {
        var result = await ChangeRoleSut().Handle(
            new ChangeProjectMemberRoleCommand(ProjectId, TargetId, "Viewer", null),
            CancellationToken.None);

        Assert.Equal(ErrorType.PreconditionRequired, result.Error!.Type);
        Assert.Equal("member.if_match.required", result.Error.Code);
        _members.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ChangeRole_forbids_a_member_from_changing_their_own_responsibility()
    {
        AllowManager();

        var result = await ChangeRoleSut().Handle(
            new ChangeProjectMemberRoleCommand(ProjectId, ActorId, "Viewer", Version),
            CancellationToken.None);

        Assert.Equal(ErrorType.Forbidden, result.Error!.Type);
        Assert.Equal("member.self_change", result.Error.Code);
    }

    [Fact]
    public async Task ChangeRole_prevents_demoting_the_last_active_manager()
    {
        AllowManager();
        var target = ProjectMember.Create(ProjectId, TargetId, ProjectResponsibility.ProjectManager, Now);
        _members
            .Setup(members => members.FindAsync(ProjectId, TargetId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(target);
        _members
            .Setup(members => members.CountActiveManagersAsync(ProjectId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);

        var result = await ChangeRoleSut().Handle(
            new ChangeProjectMemberRoleCommand(ProjectId, TargetId, "Employee", Version),
            CancellationToken.None);

        Assert.Equal(ErrorType.Conflict, result.Error!.Type);
        Assert.Equal("project.last_manager", result.Error.Code);
        Assert.Equal(ProjectResponsibility.ProjectManager, target.Responsibility);
    }

    [Fact]
    public async Task ChangeRole_allows_demoting_a_manager_when_another_active_manager_remains()
    {
        AllowManager();
        var target = ProjectMember.Create(ProjectId, TargetId, ProjectResponsibility.ProjectManager, Now);
        _members
            .Setup(members => members.FindAsync(ProjectId, TargetId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(target);
        _members
            .Setup(members => members.CountActiveManagersAsync(ProjectId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(2);
        _members.Setup(members => members.SetExpectedRowVersion(target, Version));
        _accessVersions
            .Setup(accessVersions => accessVersions.IncrementAsync(TargetId, It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var result = await ChangeRoleSut().Handle(
            new ChangeProjectMemberRoleCommand(ProjectId, TargetId, "Employee", Version),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(ProjectResponsibility.Employee, target.Responsibility);
        _accessVersions.Verify(
            accessVersions => accessVersions.IncrementAsync(TargetId, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task ChangeRole_rejects_the_same_responsibility_as_a_conflict()
    {
        AllowManager();
        var target = ProjectMember.Create(ProjectId, TargetId, ProjectResponsibility.Employee, Now);
        _members
            .Setup(members => members.FindAsync(ProjectId, TargetId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(target);

        var result = await ChangeRoleSut().Handle(
            new ChangeProjectMemberRoleCommand(ProjectId, TargetId, "Employee", Version),
            CancellationToken.None);

        Assert.Equal(ErrorType.Conflict, result.Error!.Type);
        Assert.Equal("member.role_unchanged", result.Error.Code);
    }

    [Fact]
    public async Task ChangeRole_rejects_an_inactive_target()
    {
        AllowManager();
        var target = ProjectMember.Create(ProjectId, TargetId, ProjectResponsibility.Employee, Now);
        target.Deactivate();
        _members
            .Setup(members => members.FindAsync(ProjectId, TargetId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(target);

        var result = await ChangeRoleSut().Handle(
            new ChangeProjectMemberRoleCommand(ProjectId, TargetId, "Viewer", Version),
            CancellationToken.None);

        Assert.Equal(ErrorType.Conflict, result.Error!.Type);
        Assert.Equal("member.inactive", result.Error.Code);
    }

    [Fact]
    public async Task Deactivate_requires_if_match_before_reading_membership()
    {
        var result = await DeactivateSut().Handle(
            new DeactivateProjectMemberCommand(ProjectId, TargetId, null),
            CancellationToken.None);

        Assert.Equal(ErrorType.PreconditionRequired, result.Error!.Type);
        Assert.Equal("member.if_match.required", result.Error.Code);
        _members.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Deactivate_forbids_self_deactivation()
    {
        AllowManager();

        var result = await DeactivateSut().Handle(
            new DeactivateProjectMemberCommand(ProjectId, ActorId, Version),
            CancellationToken.None);

        Assert.Equal(ErrorType.Forbidden, result.Error!.Type);
        Assert.Equal("member.self_change", result.Error.Code);
    }

    [Fact]
    public async Task Deactivate_prevents_removing_the_last_active_manager()
    {
        AllowManager();
        var target = ProjectMember.Create(ProjectId, TargetId, ProjectResponsibility.ProjectManager, Now);
        _members
            .Setup(members => members.FindAsync(ProjectId, TargetId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(target);
        _members
            .Setup(members => members.CountActiveManagersAsync(ProjectId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);

        var result = await DeactivateSut().Handle(
            new DeactivateProjectMemberCommand(ProjectId, TargetId, Version),
            CancellationToken.None);

        Assert.Equal(ErrorType.Conflict, result.Error!.Type);
        Assert.Equal("project.last_manager", result.Error.Code);
        Assert.True(target.IsActive);
    }

    [Fact]
    public async Task Deactivate_rejects_a_member_with_open_tasks()
    {
        AllowManager();
        var target = ProjectMember.Create(ProjectId, TargetId, ProjectResponsibility.Employee, Now);
        _members
            .Setup(members => members.FindAsync(ProjectId, TargetId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(target);
        _members
            .Setup(members => members.HasOpenTasksAsync(ProjectId, TargetId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var result = await DeactivateSut().Handle(
            new DeactivateProjectMemberCommand(ProjectId, TargetId, Version),
            CancellationToken.None);

        Assert.Equal(ErrorType.Conflict, result.Error!.Type);
        Assert.Equal("member.has_open_tasks", result.Error.Code);
        Assert.True(target.IsActive);
    }

    [Fact]
    public async Task Deactivate_marks_a_member_without_open_tasks_inactive()
    {
        AllowManager();
        var target = ProjectMember.Create(ProjectId, TargetId, ProjectResponsibility.Employee, Now);
        _members
            .Setup(members => members.FindAsync(ProjectId, TargetId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(target);
        _members
            .Setup(members => members.HasOpenTasksAsync(ProjectId, TargetId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        _members.Setup(members => members.SetExpectedRowVersion(target, Version));
        _accessVersions
            .Setup(accessVersions => accessVersions.IncrementAsync(TargetId, It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var result = await DeactivateSut().Handle(
            new DeactivateProjectMemberCommand(ProjectId, TargetId, Version),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.False(target.IsActive);
        _accessVersions.Verify(
            accessVersions => accessVersions.IncrementAsync(TargetId, It.IsAny<CancellationToken>()),
            Times.Once);
    }
}
