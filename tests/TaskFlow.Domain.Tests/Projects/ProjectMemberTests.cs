using TaskFlow.Domain.Common;
using TaskFlow.Domain.Projects;

namespace TaskFlow.Domain.Tests.Projects;

public class ProjectMemberTests
{
    private static readonly DateTimeOffset Now = new(2025, 1, 2, 3, 4, 5, TimeSpan.Zero);
    private static readonly Guid ProjectId = Guid.NewGuid();
    private static readonly Guid UserId = Guid.NewGuid();

    [Fact]
    public void Create_starts_active_with_the_given_responsibility_and_utc_join_time()
    {
        var member = ProjectMember.Create(ProjectId, UserId, ProjectResponsibility.Employee, Now);

        Assert.Equal(ProjectId, member.ProjectId);
        Assert.Equal(UserId, member.UserId);
        Assert.Equal(ProjectResponsibility.Employee, member.Responsibility);
        Assert.True(member.IsActive);
        Assert.Equal(Now, member.JoinedAtUtc);
        Assert.Equal(TimeSpan.Zero, member.JoinedAtUtc.Offset);
    }

    [Fact]
    public void Create_converts_a_non_utc_time_to_utc()
    {
        var local = new DateTimeOffset(2025, 1, 2, 5, 34, 5, TimeSpan.FromHours(2.5));

        var member = ProjectMember.Create(ProjectId, UserId, ProjectResponsibility.Viewer, local);

        Assert.Equal(TimeSpan.Zero, member.JoinedAtUtc.Offset);
        Assert.Equal(local.ToUniversalTime(), member.JoinedAtUtc);
    }

    [Fact]
    public void Create_rejects_an_empty_project_id()
    {
        var ex = Assert.Throws<DomainException>(
            () => ProjectMember.Create(Guid.Empty, UserId, ProjectResponsibility.Employee, Now));

        Assert.Equal("member.project_id.empty", ex.Code);
    }

    [Fact]
    public void Create_rejects_an_empty_user_id()
    {
        var ex = Assert.Throws<DomainException>(
            () => ProjectMember.Create(ProjectId, Guid.Empty, ProjectResponsibility.Employee, Now));

        Assert.Equal("member.user_id.empty", ex.Code);
    }

    [Theory]
    [InlineData((ProjectResponsibility)0)]
    [InlineData((ProjectResponsibility)99)]
    [InlineData((ProjectResponsibility)(-1))]
    public void Create_rejects_an_undefined_responsibility(ProjectResponsibility responsibility)
    {
        var ex = Assert.Throws<DomainException>(
            () => ProjectMember.Create(ProjectId, UserId, responsibility, Now));

        Assert.Equal("member.responsibility.invalid", ex.Code);
    }

    [Theory]
    [InlineData(ProjectResponsibility.ProjectManager)]
    [InlineData(ProjectResponsibility.TeamLeader)]
    [InlineData(ProjectResponsibility.Employee)]
    [InlineData(ProjectResponsibility.Viewer)]
    public void ChangeResponsibility_accepts_every_defined_responsibility(ProjectResponsibility responsibility)
    {
        var member = ProjectMember.Create(ProjectId, UserId, ProjectResponsibility.Employee, Now);

        member.ChangeResponsibility(responsibility);

        Assert.Equal(responsibility, member.Responsibility);
    }

    [Fact]
    public void ChangeResponsibility_rejects_an_undefined_value_and_leaves_the_member_unchanged()
    {
        var member = ProjectMember.Create(ProjectId, UserId, ProjectResponsibility.Employee, Now);

        var ex = Assert.Throws<DomainException>(
            () => member.ChangeResponsibility((ProjectResponsibility)42));

        Assert.Equal("member.responsibility.invalid", ex.Code);
        Assert.Equal(ProjectResponsibility.Employee, member.Responsibility);
    }

    [Fact]
    public void ChangeResponsibility_rejects_an_inactive_member()
    {
        var member = ProjectMember.Create(ProjectId, UserId, ProjectResponsibility.Employee, Now);
        member.Deactivate();

        var ex = Assert.Throws<DomainException>(
            () => member.ChangeResponsibility(ProjectResponsibility.Viewer));

        Assert.Equal("member.inactive", ex.Code);
        Assert.Equal(ProjectResponsibility.Employee, member.Responsibility);
    }

    [Fact]
    public void Deactivate_marks_the_member_inactive_and_rejects_a_second_deactivation()
    {
        var member = ProjectMember.Create(ProjectId, UserId, ProjectResponsibility.Employee, Now);

        member.Deactivate();

        Assert.False(member.IsActive);
        var ex = Assert.Throws<DomainException>(member.Deactivate);
        Assert.Equal("member.already_inactive", ex.Code);
    }

    [Fact]
    public void Reactivate_restores_activity_with_the_new_responsibility_and_join_time()
    {
        var member = ProjectMember.Create(ProjectId, UserId, ProjectResponsibility.Employee, Now);
        member.Deactivate();
        var later = Now.AddDays(3);

        member.Reactivate(ProjectResponsibility.TeamLeader, later);

        Assert.True(member.IsActive);
        Assert.Equal(ProjectResponsibility.TeamLeader, member.Responsibility);
        Assert.Equal(later, member.JoinedAtUtc);
        Assert.Equal(ProjectId, member.ProjectId);
        Assert.Equal(UserId, member.UserId);
    }

    [Fact]
    public void Reactivate_rejects_an_already_active_member()
    {
        var member = ProjectMember.Create(ProjectId, UserId, ProjectResponsibility.Employee, Now);

        var ex = Assert.Throws<DomainException>(
            () => member.Reactivate(ProjectResponsibility.Viewer, Now));

        Assert.Equal("member.already_active", ex.Code);
        Assert.Equal(ProjectResponsibility.Employee, member.Responsibility);
    }

    [Fact]
    public void Reactivate_rejects_an_undefined_responsibility()
    {
        var member = ProjectMember.Create(ProjectId, UserId, ProjectResponsibility.Employee, Now);
        member.Deactivate();

        var ex = Assert.Throws<DomainException>(
            () => member.Reactivate((ProjectResponsibility)0, Now));

        Assert.Equal("member.responsibility.invalid", ex.Code);
        Assert.False(member.IsActive);
    }
}
