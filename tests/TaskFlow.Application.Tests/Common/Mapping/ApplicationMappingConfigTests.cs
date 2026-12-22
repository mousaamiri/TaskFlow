using Mapster;
using MapsterMapper;
using TaskFlow.Application;
using TaskFlow.Application.Common.Mapping;
using TaskFlow.Application.Contracts;
using TaskFlow.Domain.Projects;
using TaskFlow.Domain.Tasks;

namespace TaskFlow.Application.Tests.Common.Mapping;

public class ApplicationMappingConfigTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);

    private static TypeAdapterConfig CreateConfig()
    {
        var config = new TypeAdapterConfig();
        config.Scan(ApplicationAssemblyReference.Assembly);
        return config;
    }

    private static IMapper CreateMapper()
    {
        var config = CreateConfig();
        config.Compile();
        return new Mapper(config);
    }

    [Fact]
    public void Application_mapping_config_compiles()
    {
        var config = new TypeAdapterConfig();
        var registers = config.Scan(ApplicationAssemblyReference.Assembly);

        config.Compile();

        Assert.Contains(registers, register => register is ApplicationMappingConfig);
    }

    [Fact]
    public void Project_maps_to_dto_with_name_from_value_object()
    {
        var mapper = CreateMapper();
        var project = Project.Create(Guid.NewGuid(), "  Migration ", "Pilot", Now);

        var dto = mapper.Map<ProjectDto>(project);

        Assert.Equal(project.Id, dto.Id);
        Assert.Equal("Migration", dto.Name);
        Assert.Equal("Pilot", dto.Description);
        Assert.Equal(project.CreatedAtUtc, dto.CreatedAtUtc);
        Assert.Equal(project.RowVersion, dto.RowVersion);
    }

    [Fact]
    public void Project_maps_null_description_to_null()
    {
        var mapper = CreateMapper();
        var project = Project.Create(Guid.NewGuid(), "Migration", null, Now);

        var dto = mapper.Map<ProjectDto>(project);

        Assert.Null(dto.Description);
    }

    [Fact]
    public void ProjectMember_maps_to_dto()
    {
        var mapper = CreateMapper();
        var member = ProjectMember.Create(Guid.NewGuid(), Guid.NewGuid(), ProjectResponsibility.TeamLeader, Now);

        var dto = mapper.Map<ProjectMemberDto>(member);

        Assert.Equal(member.ProjectId, dto.ProjectId);
        Assert.Equal(member.UserId, dto.UserId);
        Assert.Equal(ProjectResponsibility.TeamLeader, dto.Responsibility);
        Assert.True(dto.IsActive);
        Assert.Equal(member.JoinedAtUtc, dto.JoinedAtUtc);
        Assert.Equal(member.RowVersion, dto.RowVersion);
    }

    [Fact]
    public void TaskItem_maps_to_dto_with_enum_and_optional_fields()
    {
        var mapper = CreateMapper();
        var assigneeId = Guid.NewGuid();
        var dueAtUtc = Now.AddDays(3);
        var task = TaskItem.Create(
            Guid.NewGuid(),
            Guid.NewGuid(),
            "Write tests",
            "Cover mapping",
            Guid.NewGuid(),
            assigneeId,
            dueAtUtc,
            Now);

        var dto = mapper.Map<TaskDto>(task);

        Assert.Equal(task.Id, dto.Id);
        Assert.Equal(task.ProjectId, dto.ProjectId);
        Assert.Equal("Write tests", dto.Title);
        Assert.Equal("Cover mapping", dto.Description);
        Assert.Equal(TaskItemStatus.Todo, dto.Status);
        Assert.Equal(assigneeId, dto.AssigneeId);
        Assert.Equal(task.CreatedBy, dto.CreatedBy);
        Assert.Equal(dueAtUtc, dto.DueAtUtc);
        Assert.Equal(task.CreatedAtUtc, dto.CreatedAtUtc);
        Assert.Equal(task.UpdatedAtUtc, dto.UpdatedAtUtc);
        Assert.Null(dto.ReopenedAtUtc);
        Assert.Null(dto.LastReopenReason);
        Assert.Equal(task.RowVersion, dto.RowVersion);
    }

    [Fact]
    public void TaskItem_maps_null_optional_fields_to_null()
    {
        var mapper = CreateMapper();
        var task = TaskItem.Create(
            Guid.NewGuid(),
            Guid.NewGuid(),
            "Minimal",
            null,
            Guid.NewGuid(),
            null,
            null,
            Now);

        var dto = mapper.Map<TaskDto>(task);

        Assert.Null(dto.Description);
        Assert.Null(dto.AssigneeId);
        Assert.Null(dto.DueAtUtc);
        Assert.Null(dto.ReopenedAtUtc);
        Assert.Null(dto.LastReopenReason);
    }

    [Fact]
    public void TaskItem_status_enum_maps_after_transition_and_reopen()
    {
        var mapper = CreateMapper();
        var task = TaskItem.Create(
            Guid.NewGuid(),
            Guid.NewGuid(),
            "Flow",
            null,
            Guid.NewGuid(),
            null,
            null,
            Now);

        task.ChangeStatus(TaskItemStatus.InProgress, Now);
        Assert.Equal(TaskItemStatus.InProgress, mapper.Map<TaskDto>(task).Status);

        task.ChangeStatus(TaskItemStatus.Done, Now);
        Assert.Equal(TaskItemStatus.Done, mapper.Map<TaskDto>(task).Status);

        task.Reopen("Regression", Now.AddHours(1));
        var reopened = mapper.Map<TaskDto>(task);
        Assert.Equal(TaskItemStatus.Todo, reopened.Status);
        Assert.Equal("Regression", reopened.LastReopenReason);
        Assert.Equal(Now.AddHours(1), reopened.ReopenedAtUtc);
    }

    [Fact]
    public void PagedResult_maps_items_and_paging_metadata()
    {
        var config = CreateConfig();
        config.NewConfig<ProjectDto, ProjectSummary>();
        config.Compile();
        var mapper = new Mapper(config);
        var project = Project.Create(Guid.NewGuid(), "Migration", "Pilot", Now);
        var source = new PagedResult<ProjectDto>(
            [mapper.Map<ProjectDto>(project)],
            Offset: 20,
            PageSize: 10,
            TotalCount: 35);

        var destination = mapper.Map<PagedResult<ProjectSummary>>(source);

        Assert.Equal(20, destination.Offset);
        Assert.Equal(10, destination.PageSize);
        Assert.Equal(35, destination.TotalCount);
        var item = Assert.Single(destination.Items);
        Assert.Equal(project.Id, item.Id);
        Assert.Equal("Migration", item.Name);
    }

    [Fact]
    public void Domain_dtos_expose_no_identity_secret_properties()
    {
        var forbidden = new[] { "PasswordHash", "SecurityStamp", "NormalizedEmail", "ConcurrencyStamp", "Password" };

        foreach (var type in new[] { typeof(ProjectDto), typeof(ProjectMemberDto), typeof(TaskDto) })
        {
            var names = type.GetProperties().Select(property => property.Name).ToArray();
            Assert.DoesNotContain(names, forbidden.Contains);
        }
    }

    private sealed record ProjectSummary(Guid Id, string Name);
}
