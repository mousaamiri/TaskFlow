using Mapster;
using TaskFlow.API.Common;
using TaskFlow.API.Contracts;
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

namespace TaskFlow.API.Mapping;

/// <summary>
/// Explicit mappings owned by the HTTP layer: Application DTOs to response contracts and request bodies to
/// Application commands. RowVersion is never mapped to a response (only formatted as an ETag), and
/// server-controlled command fields are ignored so controllers can only supply them from route/headers.
/// </summary>
public sealed class ApiMappingConfig : IRegister
{
    public void Register(TypeAdapterConfig config)
    {
        config.NewConfig<ProjectDto, ProjectResponse>();

        config.NewConfig<TaskDto, TaskResponse>()
            .Map(destination => destination.Status, source => source.Status.ToString())
            .Map(destination => destination.ETag, source => ETagHelper.Format(source.RowVersion));

        config.NewConfig<ProjectMemberDto, ProjectMemberResponse>()
            .Map(destination => destination.Responsibility, source => source.Responsibility.ToString())
            .Map(destination => destination.ETag, source => ETagHelper.Format(source.RowVersion));

        config.NewConfig<UserClaim, MeClaimResponse>();
        config.NewConfig<CurrentUserDto, MeResponse>();

        config.NewConfig<AccessToken, LoginResponse>()
            .Map(destination => destination.AccessToken, source => source.Token)
            .Map(destination => destination.TokenType, _ => "Bearer")
            .Map(destination => destination.Status, _ => "authenticated");

        config.NewConfig<TwoFactorChallengeIssued, TwoFactorChallengeResponse>()
            .Map(
                destination => destination.Status,
                source => source.EnrollmentRequired ? "requiresEnrollment" : "requiresTwoFactor");
        config.NewConfig<TwoFactorSetupResult, TwoFactorSetupResponse>();
        config.NewConfig<TwoFactorSetupConfirmation, RecoveryCodesResponse>();
        config.NewConfig<RecoveryCodesResult, RecoveryCodesResponse>();
        config.NewConfig<EnrollmentCompleted, TwoFactorEnrollmentResponse>()
            .Map(destination => destination.AccessToken, source => source.Session.AccessToken.Token)
            .Map(destination => destination.TokenType, _ => "Bearer")
            .Map(destination => destination.ExpiresAtUtc, source => source.Session.AccessToken.ExpiresAtUtc)
            .Map(destination => destination.Status, _ => "authenticated");

        config.NewConfig<RoleDto, RoleResponse>();
        config.NewConfig<PermissionDto, PermissionResponse>();
        config.NewConfig<RolePermissionsDto, RolePermissionsResponse>();
        config.NewConfig<UserRolesDto, UserRolesResponse>();
        config.NewConfig<UserPermissionsDto, UserPermissionsResponse>();
        config.NewConfig<GrantDto, GrantResponse>();
        config.NewConfig<UserGrantsDto, UserGrantsResponse>();

        config.NewConfig<CreateProjectRequest, CreateProjectCommand>();

        config.NewConfig<UpdateProjectRequest, UpdateProjectCommand>()
            .Ignore(destination => destination.Id)
            .Ignore(destination => destination.ExpectedRowVersion);

        config.NewConfig<CreateTaskRequest, CreateTaskCommand>()
            .Ignore(destination => destination.ProjectId);

        config.NewConfig<UpdateTaskRequest, UpdateTaskCommand>()
            .Ignore(destination => destination.ProjectId)
            .Ignore(destination => destination.TaskId)
            .Ignore(destination => destination.ExpectedRowVersion);

        config.NewConfig<ChangeTaskStatusRequest, ChangeTaskStatusCommand>()
            .Ignore(destination => destination.ProjectId)
            .Ignore(destination => destination.TaskId)
            .Ignore(destination => destination.ExpectedRowVersion);

        config.NewConfig<AssignTaskRequest, AssignTaskCommand>()
            .Ignore(destination => destination.ProjectId)
            .Ignore(destination => destination.TaskId)
            .Ignore(destination => destination.ExpectedRowVersion);

        config.NewConfig<ReopenTaskRequest, ReopenTaskCommand>()
            .Ignore(destination => destination.ProjectId)
            .Ignore(destination => destination.TaskId)
            .Ignore(destination => destination.ExpectedRowVersion);

        config.NewConfig<AddProjectMemberRequest, AddProjectMemberCommand>()
            .Ignore(destination => destination.ProjectId)
            .Ignore(destination => destination.ExpectedRowVersion);

        config.NewConfig<ChangeProjectMemberRoleRequest, ChangeProjectMemberRoleCommand>()
            .Ignore(destination => destination.ProjectId)
            .Ignore(destination => destination.UserId)
            .Ignore(destination => destination.ExpectedRowVersion);

        config.NewConfig<CreateGrantRequest, CreateGrantCommand>()
            .Ignore(destination => destination.UserId);
    }
}
