using FluentValidation;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using TaskFlow.API.Tests.Infrastructure;
using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Auth;
using TaskFlow.Application.Auth.GetCurrentUser;
using TaskFlow.Application.Behaviors;
using TaskFlow.Application.Common;
using TaskFlow.Application.Contracts;
using TaskFlow.Application.Projects.Commands.CreateProject;
using TaskFlow.Application.Projects.Commands.DeleteProject;
using TaskFlow.Application.Projects.Commands.UpdateProject;
using TaskFlow.Application.Projects.Queries.GetProjectById;
using TaskFlow.Application.Projects.Queries.GetProjects;
using TaskFlow.Application.Rbac;
using TaskFlow.Application.Rbac.Commands;
using TaskFlow.Application.Rbac.Queries;
using TaskFlow.Infrastructure.Identity;
using TaskFlow.Infrastructure.Security;

namespace TaskFlow.API.Tests;

/// <summary>
/// Proves the composition root really wires MediatR: the sender resolves, every use-case handler is
/// discoverable and the unit-of-work behavior is attached to the pipeline. The HTTP integration tests
/// cover the other half, that a request travels Controller then ISender then handler.
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class MediatRRegistrationTests(TaskFlowApiFactory factory)
{
    [Fact]
    public void Api_resolves_the_sender_and_every_use_case_handler()
    {
        using var scope = factory.Services.CreateScope();
        var provider = scope.ServiceProvider;

        Assert.NotNull(provider.GetService<ISender>());

        Assert.NotNull(provider.GetService<IRequestHandler<CreateProjectCommand, Result<Guid>>>());
        Assert.NotNull(provider.GetService<IRequestHandler<UpdateProjectCommand, Result>>());
        Assert.NotNull(provider.GetService<IRequestHandler<DeleteProjectCommand, Result>>());
        Assert.NotNull(provider.GetService<IRequestHandler<GetProjectByIdQuery, Result<ProjectDto>>>());
        Assert.NotNull(provider.GetService<IRequestHandler<GetProjectsQuery, Result<PagedResult<ProjectDto>>>>());

        Assert.NotNull(provider.GetService<IRequestHandler<Register, Result>>());
        Assert.NotNull(provider.GetService<IRequestHandler<Login, Result<LoginOutcome>>>());
        Assert.NotNull(provider.GetService<IRequestHandler<CompleteTwoFactorLogin, Result<SessionTokens>>>());
        Assert.NotNull(provider.GetService<IRequestHandler<BeginTwoFactorEnrollment, Result<TwoFactorSetupResult>>>());
        Assert.NotNull(provider.GetService<IRequestHandler<ConfirmTwoFactorEnrollment, Result<EnrollmentCompleted>>>());
        Assert.NotNull(provider.GetService<IRequestHandler<BeginTwoFactorSetup, Result<TwoFactorSetupResult>>>());
        Assert.NotNull(provider.GetService<IRequestHandler<ConfirmTwoFactorSetup, Result<TwoFactorSetupConfirmation>>>());
        Assert.NotNull(provider.GetService<IRequestHandler<RegenerateRecoveryCodes, Result<RecoveryCodesResult>>>());
        Assert.NotNull(provider.GetService<IRequestHandler<DisableTwoFactor, Result>>());
        Assert.NotNull(provider.GetService<IRequestHandler<RefreshSession, Result<SessionTokens>>>());
        Assert.NotNull(provider.GetService<IRequestHandler<LogoutSession, Result>>());
        Assert.NotNull(provider.GetService<IRequestHandler<LogoutAllSessions, Result>>());
        Assert.NotNull(provider.GetService<IRequestHandler<ConfirmEmail, Result>>());
        Assert.NotNull(provider.GetService<IRequestHandler<ResendConfirmation, Result>>());
        Assert.NotNull(provider.GetService<IRequestHandler<ForgotPassword, Result>>());
        Assert.NotNull(provider.GetService<IRequestHandler<ResetPassword, Result>>());
        Assert.NotNull(provider.GetService<IRequestHandler<GetCurrentUserQuery, Result<CurrentUserDto>>>());

        Assert.NotNull(provider.GetService<IRequestHandler<GetRolesQuery, Result<IReadOnlyList<RoleDto>>>>());
        Assert.NotNull(provider.GetService<IRequestHandler<GetPermissionsQuery, Result<IReadOnlyList<PermissionDto>>>>());
        Assert.NotNull(provider.GetService<IRequestHandler<GetRolePermissionsQuery, Result<RolePermissionsDto>>>());
        Assert.NotNull(provider.GetService<IRequestHandler<GetUserRolesQuery, Result<UserRolesDto>>>());
        Assert.NotNull(provider.GetService<IRequestHandler<GetUserPermissionsQuery, Result<UserPermissionsDto>>>());
        Assert.NotNull(provider.GetService<IRequestHandler<GetUserGrantsQuery, Result<UserGrantsDto>>>());
        Assert.NotNull(provider.GetService<IRequestHandler<GetCurrentUserPermissionsQuery, Result<IReadOnlyList<string>>>>());
        Assert.NotNull(provider.GetService<IRequestHandler<AddRolePermissionCommand, Result>>());
        Assert.NotNull(provider.GetService<IRequestHandler<RemoveRolePermissionCommand, Result>>());
        Assert.NotNull(provider.GetService<IRequestHandler<AssignRoleCommand, Result>>());
        Assert.NotNull(provider.GetService<IRequestHandler<RemoveRoleCommand, Result>>());
        Assert.NotNull(provider.GetService<IRequestHandler<CreateGrantCommand, Result<GrantDto>>>());
        Assert.NotNull(provider.GetService<IRequestHandler<RevokeGrantCommand, Result>>());

        Assert.NotNull(provider.GetService<ITokenService>());
        Assert.NotNull(provider.GetService<ISessionService>());
        Assert.NotNull(provider.GetService<IUserClaimsProvider>());
        Assert.NotNull(provider.GetService<ICurrentUser>());
        Assert.NotNull(provider.GetService<IPermissionService>());
        Assert.NotNull(provider.GetService<IRbacStore>());
        Assert.NotNull(provider.GetService<IPrivilegedAssurance>());
        Assert.NotNull(provider.GetService<ITwoFactorService>());
        Assert.NotNull(provider.GetService<IAuditLogWriter>());
        Assert.NotNull(provider.GetService<IEmergencyRecoveryService>());
        Assert.NotNull(provider.GetService<ISessionCleanupService>());
        Assert.NotNull(provider.GetService<IValidateOptions<JwtOptions>>());
        Assert.NotNull(provider.GetService<IValidateOptions<RefreshOptions>>());
        Assert.NotNull(provider.GetService<IValidateOptions<SessionCleanupOptions>>());
        var jwtOptions = provider.GetRequiredService<IOptions<JwtOptions>>();
        Assert.Equal(JwtTestConfiguration.Issuer, jwtOptions.Value.Issuer);
        Assert.Equal(JwtTestConfiguration.Audience, jwtOptions.Value.Audience);
    }

    [Fact]
    public void Api_attaches_the_unit_of_work_and_validation_behaviors_to_commands()
    {
        using var scope = factory.Services.CreateScope();
        var provider = scope.ServiceProvider;

        var behaviors = provider.GetServices<IPipelineBehavior<CreateProjectCommand, Result<Guid>>>().ToArray();

        Assert.Equal(3, behaviors.Length);
        Assert.Contains(behaviors, behavior => behavior is UnitOfWorkBehavior<CreateProjectCommand, Result<Guid>>);
        Assert.Contains(behaviors, behavior => behavior is AuthorizationBehavior<CreateProjectCommand, Result<Guid>>);
        Assert.Contains(behaviors, behavior => behavior is ValidationBehavior<CreateProjectCommand, Result<Guid>>);
    }

    [Fact]
    public void Api_registers_the_request_validators()
    {
        using var scope = factory.Services.CreateScope();
        var provider = scope.ServiceProvider;

        Assert.IsType<UpdateProjectCommandValidator>(provider.GetRequiredService<IValidator<UpdateProjectCommand>>());
        Assert.IsType<DeleteProjectCommandValidator>(provider.GetRequiredService<IValidator<DeleteProjectCommand>>());
        Assert.IsType<GetProjectsQueryValidator>(provider.GetRequiredService<IValidator<GetProjectsQuery>>());
        Assert.IsType<RegisterValidator>(provider.GetRequiredService<IValidator<Register>>());
        Assert.IsType<LoginValidator>(provider.GetRequiredService<IValidator<Login>>());
        Assert.IsType<ConfirmEmailValidator>(provider.GetRequiredService<IValidator<ConfirmEmail>>());
        Assert.IsType<ResendConfirmationValidator>(provider.GetRequiredService<IValidator<ResendConfirmation>>());
        Assert.IsType<ForgotPasswordValidator>(provider.GetRequiredService<IValidator<ForgotPassword>>());
        Assert.IsType<ResetPasswordValidator>(provider.GetRequiredService<IValidator<ResetPassword>>());
    }
}
