using System.Text.Json;
using Mapster;
using MapsterMapper;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TaskFlow.API;
using TaskFlow.API.Common;
using TaskFlow.API.Contracts;
using TaskFlow.API.Mapping;
using TaskFlow.Application;
using TaskFlow.Application.Common.Mapping;
using TaskFlow.Application.Contracts;
using TaskFlow.Application.Projects.Commands.CreateProject;
using TaskFlow.Application.Projects.Commands.UpdateProject;
using TaskFlow.Application.Projects.Members.Commands.AddProjectMember;
using TaskFlow.Application.Projects.Members.Commands.ChangeProjectMemberRole;
using TaskFlow.Application.Rbac;
using TaskFlow.Application.Rbac.Commands;
using TaskFlow.Application.Tasks.Commands.AssignTask;
using TaskFlow.Application.Tasks.Commands.ChangeTaskStatus;
using TaskFlow.Application.Tasks.Commands.CreateTask;
using TaskFlow.Application.Tasks.Commands.ReopenTask;
using TaskFlow.Application.Tasks.Commands.UpdateTask;
using TaskFlow.Domain.Projects;
using TaskFlow.Domain.Tasks;

namespace TaskFlow.API.Tests.Mapping;

public class ApiMappingConfigTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
    private static readonly byte[] Version = [1, 2, 3, 4];
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    private static TypeAdapterConfig CreateConfig()
    {
        var config = new TypeAdapterConfig();
        config.Scan(typeof(ApiMappingConfig).Assembly, ApplicationAssemblyReference.Assembly);
        return config;
    }

    private static IMapper CreateMapper()
    {
        var config = CreateConfig();
        config.Compile();
        return new Mapper(config);
    }

    [Fact]
    public void Api_mapping_config_compiles_and_scans_both_layers()
    {
        var config = new TypeAdapterConfig();
        var registers = config.Scan(typeof(ApiMappingConfig).Assembly, ApplicationAssemblyReference.Assembly);

        config.Compile();

        Assert.Contains(registers, register => register is ApiMappingConfig);
        Assert.Contains(registers, register => register is ApplicationMappingConfig);
    }

    [Fact]
    public void Composition_root_registers_a_singleton_config_and_a_resolvable_mapper()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddApi(new ConfigurationBuilder().Build());
        services.AddApplication();
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        var config = scope.ServiceProvider.GetRequiredService<TypeAdapterConfig>();
        var mapper = scope.ServiceProvider.GetRequiredService<IMapper>();

        Assert.Same(config, scope.ServiceProvider.GetRequiredService<TypeAdapterConfig>());
        var response = mapper.Map<ProjectResponse>(new ProjectDto(Guid.NewGuid(), "Migration", null, Now, Version));
        Assert.Equal("Migration", response.Name);
    }

    [Fact]
    public void Mapping_config_is_shared_across_scopes_but_not_providers()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddApi(new ConfigurationBuilder().Build());
        services.AddApplication();
        using var provider = services.BuildServiceProvider();
        using var secondProvider = services.BuildServiceProvider();
        using var firstScope = provider.CreateScope();
        using var secondScope = provider.CreateScope();

        var config = firstScope.ServiceProvider.GetRequiredService<TypeAdapterConfig>();
        Assert.Same(config, secondScope.ServiceProvider.GetRequiredService<TypeAdapterConfig>());
        Assert.NotSame(config, secondProvider.GetRequiredService<TypeAdapterConfig>());
        var mapper = secondScope.ServiceProvider.GetRequiredService<IMapper>();
        var response = mapper.Map<ProjectResponse>(new ProjectDto(Guid.NewGuid(), "Migration", null, Now, Version));
        Assert.Equal("Migration", response.Name);
    }

    [Fact]
    public void ProjectDto_maps_to_ProjectResponse_without_row_version()
    {
        var mapper = CreateMapper();
        var dto = new ProjectDto(Guid.NewGuid(), "Migration", "Pilot", Now, Version);

        var response = mapper.Map<ProjectResponse>(dto);

        Assert.Equal(dto.Id, response.Id);
        Assert.Equal("Migration", response.Name);
        Assert.Equal("Pilot", response.Description);
        Assert.Equal(Now, response.CreatedAtUtc);
        Assert.Null(typeof(ProjectResponse).GetProperty("RowVersion"));
    }

    [Fact]
    public void TaskDto_maps_to_TaskResponse_with_status_string_and_etag()
    {
        var mapper = CreateMapper();
        var dto = new TaskDto(
            Guid.NewGuid(),
            Guid.NewGuid(),
            "Write tests",
            "Cover mapping",
            TaskItemStatus.InProgress,
            Guid.NewGuid(),
            Guid.NewGuid(),
            Now.AddDays(1),
            Now,
            Now.AddMinutes(5),
            null,
            null,
            Version);

        var response = mapper.Map<TaskResponse>(dto);

        Assert.Equal(dto.Id, response.Id);
        Assert.Equal(dto.ProjectId, response.ProjectId);
        Assert.Equal("Write tests", response.Title);
        Assert.Equal("Cover mapping", response.Description);
        Assert.Equal("InProgress", response.Status);
        Assert.Equal(dto.AssigneeId, response.AssigneeId);
        Assert.Equal(dto.CreatedBy, response.CreatedBy);
        Assert.Equal(dto.DueAtUtc, response.DueAtUtc);
        Assert.Equal(dto.CreatedAtUtc, response.CreatedAtUtc);
        Assert.Equal(dto.UpdatedAtUtc, response.UpdatedAtUtc);
        Assert.Null(response.ReopenedAtUtc);
        Assert.Null(response.LastReopenReason);
        Assert.Equal(ETagHelper.Format(Version), response.ETag);
        Assert.Null(typeof(TaskResponse).GetProperty("RowVersion"));
    }

    [Fact]
    public void ProjectMemberDto_maps_to_ProjectMemberResponse_with_responsibility_and_etag()
    {
        var mapper = CreateMapper();
        var dto = new ProjectMemberDto(
            Guid.NewGuid(),
            Guid.NewGuid(),
            ProjectResponsibility.TeamLeader,
            true,
            Now,
            Version);

        var response = mapper.Map<ProjectMemberResponse>(dto);

        Assert.Equal(dto.ProjectId, response.ProjectId);
        Assert.Equal(dto.UserId, response.UserId);
        Assert.Equal("TeamLeader", response.Responsibility);
        Assert.True(response.IsActive);
        Assert.Equal(Now, response.JoinedAtUtc);
        Assert.Equal(ETagHelper.Format(Version), response.ETag);
        Assert.Null(typeof(ProjectMemberResponse).GetProperty("RowVersion"));
    }

    [Fact]
    public void CurrentUserDto_maps_to_MeResponse_with_nested_claims()
    {
        var mapper = CreateMapper();
        var dto = new CurrentUserDto(
            Guid.NewGuid(),
            "operator@example.com",
            true,
            ["ProjectManager"],
            [new UserClaim("permission", "Projects.Read"), new UserClaim("role", "ProjectManager")]);

        var response = mapper.Map<MeResponse>(dto);

        Assert.Equal(dto.UserId, response.UserId);
        Assert.Equal(dto.UserName, response.UserName);
        Assert.True(response.IsAuthenticated);
        Assert.Equal(new[] { "ProjectManager" }, response.Roles);
        Assert.Equal(2, response.Claims.Count);
        Assert.Equal("permission", response.Claims[0].Type);
        Assert.Equal("Projects.Read", response.Claims[0].Value);
        Assert.Equal("role", response.Claims[1].Type);
        Assert.Equal("ProjectManager", response.Claims[1].Value);
    }

    [Fact]
    public void AccessToken_maps_to_LoginResponse_with_bearer_token_type()
    {
        var mapper = CreateMapper();
        var token = new AccessToken("signed-token", Now.AddMinutes(15));

        var response = mapper.Map<LoginResponse>(token);

        Assert.Equal("signed-token", response.AccessToken);
        Assert.Equal("Bearer", response.TokenType);
        Assert.Equal(token.ExpiresAtUtc, response.ExpiresAtUtc);
        Assert.Equal("authenticated", response.Status);
    }

    [Fact]
    public void Admin_role_and_permission_dtos_map_to_responses()
    {
        var mapper = CreateMapper();
        var roleId = Guid.NewGuid();
        var role = new RoleDto(roleId, "ProjectManager", true);
        var permission = new PermissionDto("Projects.Read", "Read projects", false);

        var roleResponse = mapper.Map<RoleResponse>(role);
        var permissionResponse = mapper.Map<PermissionResponse>(permission);

        Assert.Equal(roleId, roleResponse.Id);
        Assert.Equal("ProjectManager", roleResponse.Name);
        Assert.True(roleResponse.IsPrivileged);
        Assert.Equal("Projects.Read", permissionResponse.Code);
        Assert.Equal("Read projects", permissionResponse.Description);
        Assert.False(permissionResponse.IsAdministrative);
    }

    [Fact]
    public void Admin_role_permissions_and_user_permissions_map_to_responses()
    {
        var mapper = CreateMapper();
        var roleId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var rolePermissions = new RolePermissionsDto(roleId, "ProjectManager", ["Projects.Read", "Projects.Update"]);
        var userPermissions = new UserPermissionsDto(userId, ["Projects.Read"]);

        var rolePermissionsResponse = mapper.Map<RolePermissionsResponse>(rolePermissions);
        var userPermissionsResponse = mapper.Map<UserPermissionsResponse>(userPermissions);

        Assert.Equal(roleId, rolePermissionsResponse.RoleId);
        Assert.Equal("ProjectManager", rolePermissionsResponse.RoleName);
        Assert.Equal(new[] { "Projects.Read", "Projects.Update" }, rolePermissionsResponse.Permissions);
        Assert.Equal(userId, userPermissionsResponse.UserId);
        Assert.Equal(new[] { "Projects.Read" }, userPermissionsResponse.Permissions);
    }

    [Fact]
    public void Admin_user_roles_and_grants_map_nested_collections()
    {
        var mapper = CreateMapper();
        var userId = Guid.NewGuid();
        var roles = new UserRolesDto(userId, [new RoleDto(Guid.NewGuid(), "ProjectManager", true)]);
        var grants = new UserGrantsDto(
            userId,
            [
                new GrantDto(
                    Guid.NewGuid(),
                    userId,
                    "Projects.Read",
                    Guid.NewGuid(),
                    "Temporary access",
                    Now,
                    Now.AddDays(2),
                    null,
                    null),
            ]);

        var rolesResponse = mapper.Map<UserRolesResponse>(roles);
        var grantsResponse = mapper.Map<UserGrantsResponse>(grants);

        Assert.Equal(userId, rolesResponse.UserId);
        var role = Assert.Single(rolesResponse.Roles);
        Assert.Equal("ProjectManager", role.Name);
        Assert.True(role.IsPrivileged);

        Assert.Equal(userId, grantsResponse.UserId);
        var grant = Assert.Single(grantsResponse.Grants);
        Assert.Equal("Projects.Read", grant.PermissionCode);
        Assert.Equal("Temporary access", grant.Reason);
        Assert.Equal(Now.AddDays(2), grant.ExpiresAtUtc);
        Assert.Null(grant.RevokedAtUtc);
        Assert.Null(grant.RevokedBy);
    }

    [Fact]
    public void PagedResult_of_project_dtos_maps_to_paged_result_of_responses()
    {
        var mapper = CreateMapper();
        var source = new PagedResult<ProjectDto>(
            [new ProjectDto(Guid.NewGuid(), "Migration", "Pilot", Now, Version)],
            Offset: 5,
            PageSize: 10,
            TotalCount: 42);

        var destination = mapper.Map<PagedResult<ProjectResponse>>(source);

        Assert.Equal(5, destination.Offset);
        Assert.Equal(10, destination.PageSize);
        Assert.Equal(42, destination.TotalCount);
        var item = Assert.Single(destination.Items);
        Assert.Equal("Migration", item.Name);
    }

    [Fact]
    public void Responses_serialize_with_etag_and_without_row_version()
    {
        var mapper = CreateMapper();
        var task = mapper.Map<TaskResponse>(new TaskDto(
            Guid.NewGuid(),
            Guid.NewGuid(),
            "Write tests",
            null,
            TaskItemStatus.Done,
            null,
            Guid.NewGuid(),
            null,
            Now,
            Now,
            null,
            null,
            Version));
        var member = mapper.Map<ProjectMemberResponse>(new ProjectMemberDto(
            Guid.NewGuid(),
            Guid.NewGuid(),
            ProjectResponsibility.Viewer,
            true,
            Now,
            Version));

        using var taskJson = JsonDocument.Parse(JsonSerializer.Serialize(task, WebJson));
        using var memberJson = JsonDocument.Parse(JsonSerializer.Serialize(member, WebJson));

        Assert.Equal("Done", taskJson.RootElement.GetProperty("status").GetString());
        Assert.True(taskJson.RootElement.TryGetProperty("etag", out _));
        Assert.False(taskJson.RootElement.TryGetProperty("rowVersion", out _));
        Assert.True(memberJson.RootElement.TryGetProperty("etag", out _));
        Assert.False(memberJson.RootElement.TryGetProperty("rowVersion", out _));
    }

    [Fact]
    public void Create_project_request_maps_to_command()
    {
        var mapper = CreateMapper();

        var command = mapper.Map<CreateProjectCommand>(new CreateProjectRequest("Migration", "Pilot"));

        Assert.Equal("Migration", command.Name);
        Assert.Equal("Pilot", command.Description);
    }

    [Fact]
    public void Update_project_request_ignores_server_fields_until_explicit_route_values_are_applied()
    {
        var mapper = CreateMapper();
        var body = JsonSerializer.Deserialize<UpdateProjectRequest>(
            """{"name":"Renamed","description":"D","id":"22222222-2222-2222-2222-222222222222","expectedRowVersion":"AQID"}""",
            WebJson)!;

        var mapped = mapper.Map<UpdateProjectCommand>(body);

        Assert.Equal(Guid.Empty, mapped.Id);
        Assert.Null(mapped.ExpectedRowVersion);
        Assert.Equal("Renamed", mapped.Name);
        Assert.Equal("D", mapped.Description);

        var routeId = Guid.NewGuid();
        var command = mapped with { Id = routeId, ExpectedRowVersion = Version };
        Assert.Equal(routeId, command.Id);
        Assert.Equal(Version, command.ExpectedRowVersion);
    }

    [Fact]
    public void Create_task_request_ignores_project_and_creator_until_explicit_route_value_is_applied()
    {
        var mapper = CreateMapper();
        var body = JsonSerializer.Deserialize<CreateTaskRequest>(
            """{"title":"T","description":"D","assigneeId":null,"dueAtUtc":null,"projectId":"22222222-2222-2222-2222-222222222222","createdBy":"33333333-3333-3333-3333-333333333333"}""",
            WebJson)!;

        var mapped = mapper.Map<CreateTaskCommand>(body);

        Assert.Equal(Guid.Empty, mapped.ProjectId);
        Assert.Equal("T", mapped.Title);
        Assert.Equal("D", mapped.Description);

        var projectId = Guid.NewGuid();
        var command = mapped with { ProjectId = projectId };
        Assert.Equal(projectId, command.ProjectId);
    }

    [Fact]
    public void Update_task_request_ignores_ids_and_version_until_explicit_values_are_applied()
    {
        var mapper = CreateMapper();

        var mapped = mapper.Map<UpdateTaskCommand>(new UpdateTaskRequest("T", "D", Now.AddDays(1)));

        Assert.Equal(Guid.Empty, mapped.ProjectId);
        Assert.Equal(Guid.Empty, mapped.TaskId);
        Assert.Null(mapped.ExpectedRowVersion);
        Assert.Equal("T", mapped.Title);
        Assert.Equal("D", mapped.Description);
        Assert.Equal(Now.AddDays(1), mapped.DueAtUtc);

        var projectId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var command = mapped with { ProjectId = projectId, TaskId = taskId, ExpectedRowVersion = Version };
        Assert.Equal(projectId, command.ProjectId);
        Assert.Equal(taskId, command.TaskId);
        Assert.Equal(Version, command.ExpectedRowVersion);
    }

    [Fact]
    public void Change_task_status_request_ignores_ids_and_version_until_explicit_values_are_applied()
    {
        var mapper = CreateMapper();

        var mapped = mapper.Map<ChangeTaskStatusCommand>(new ChangeTaskStatusRequest("InProgress"));

        Assert.Equal(Guid.Empty, mapped.ProjectId);
        Assert.Equal(Guid.Empty, mapped.TaskId);
        Assert.Null(mapped.ExpectedRowVersion);
        Assert.Equal("InProgress", mapped.Status);

        var projectId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var command = mapped with { ProjectId = projectId, TaskId = taskId, ExpectedRowVersion = Version };
        Assert.Equal(projectId, command.ProjectId);
        Assert.Equal(taskId, command.TaskId);
        Assert.Equal(Version, command.ExpectedRowVersion);
    }

    [Fact]
    public void Assign_task_request_ignores_ids_and_version_until_explicit_values_are_applied()
    {
        var mapper = CreateMapper();
        var assigneeId = Guid.NewGuid();

        var mapped = mapper.Map<AssignTaskCommand>(new AssignTaskRequest(assigneeId));

        Assert.Equal(Guid.Empty, mapped.ProjectId);
        Assert.Equal(Guid.Empty, mapped.TaskId);
        Assert.Null(mapped.ExpectedRowVersion);
        Assert.Equal(assigneeId, mapped.AssigneeId);

        var projectId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var command = mapped with { ProjectId = projectId, TaskId = taskId, ExpectedRowVersion = Version };
        Assert.Equal(projectId, command.ProjectId);
        Assert.Equal(taskId, command.TaskId);
        Assert.Equal(Version, command.ExpectedRowVersion);
    }

    [Fact]
    public void Reopen_task_request_ignores_ids_and_version_until_explicit_values_are_applied()
    {
        var mapper = CreateMapper();

        var mapped = mapper.Map<ReopenTaskCommand>(new ReopenTaskRequest("Regression"));

        Assert.Equal(Guid.Empty, mapped.ProjectId);
        Assert.Equal(Guid.Empty, mapped.TaskId);
        Assert.Null(mapped.ExpectedRowVersion);
        Assert.Equal("Regression", mapped.Reason);

        var projectId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var command = mapped with { ProjectId = projectId, TaskId = taskId, ExpectedRowVersion = Version };
        Assert.Equal(projectId, command.ProjectId);
        Assert.Equal(taskId, command.TaskId);
        Assert.Equal(Version, command.ExpectedRowVersion);
    }

    [Fact]
    public void Add_project_member_request_ignores_project_id_until_explicit_route_value_is_applied()
    {
        var mapper = CreateMapper();
        var userId = Guid.NewGuid();
        var body = JsonSerializer.Deserialize<AddProjectMemberRequest>(
            $$"""{"userId":"{{userId}}","responsibility":"TeamLeader","projectId":"22222222-2222-2222-2222-222222222222","expectedRowVersion":"AQID"}""",
            WebJson)!;

        var mapped = mapper.Map<AddProjectMemberCommand>(body);

        Assert.Equal(Guid.Empty, mapped.ProjectId);
        Assert.Null(mapped.ExpectedRowVersion);
        Assert.Equal(userId, mapped.UserId);
        Assert.Equal("TeamLeader", mapped.Responsibility);

        var projectId = Guid.NewGuid();
        var command = mapped with { ProjectId = projectId, ExpectedRowVersion = Version };
        Assert.Equal(projectId, command.ProjectId);
        Assert.Equal(Version, command.ExpectedRowVersion);
    }

    [Fact]
    public void Change_project_member_role_request_ignores_ids_and_version_until_explicit_values_are_applied()
    {
        var mapper = CreateMapper();

        var mapped = mapper.Map<ChangeProjectMemberRoleCommand>(
            new ChangeProjectMemberRoleRequest("Viewer"));

        Assert.Equal(Guid.Empty, mapped.ProjectId);
        Assert.Equal(Guid.Empty, mapped.UserId);
        Assert.Null(mapped.ExpectedRowVersion);
        Assert.Equal("Viewer", mapped.Responsibility);

        var projectId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var command = mapped with { ProjectId = projectId, UserId = userId, ExpectedRowVersion = Version };
        Assert.Equal(projectId, command.ProjectId);
        Assert.Equal(userId, command.UserId);
        Assert.Equal(Version, command.ExpectedRowVersion);
    }

    [Fact]
    public void Create_grant_request_ignores_user_id_until_explicit_route_value_is_applied()
    {
        var mapper = CreateMapper();
        var expiresAtUtc = Now.AddDays(1);

        var mapped = mapper.Map<CreateGrantCommand>(
            new CreateGrantRequest("Projects.Read", "Temporary access", expiresAtUtc));

        Assert.Equal(Guid.Empty, mapped.UserId);
        Assert.Equal("Projects.Read", mapped.PermissionCode);
        Assert.Equal("Temporary access", mapped.Reason);
        Assert.Equal(expiresAtUtc, mapped.ExpiresAtUtc);

        var userId = Guid.NewGuid();
        var command = mapped with { UserId = userId };
        Assert.Equal(userId, command.UserId);
    }
}
