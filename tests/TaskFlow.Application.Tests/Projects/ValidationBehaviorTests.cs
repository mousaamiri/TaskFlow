using FluentValidation;
using FluentValidation.Results;
using Moq;
using TaskFlow.Application.Auth;
using TaskFlow.Application.Behaviors;
using TaskFlow.Application.Common;
using TaskFlow.Application.Contracts;
using TaskFlow.Application.Projects.Commands.CreateProject;
using TaskFlow.Application.Projects.Commands.DeleteProject;
using TaskFlow.Application.Projects.Commands.UpdateProject;
using TaskFlow.Application.Projects.Queries.GetProjects;

namespace TaskFlow.Application.Tests.Projects;

public class ValidationBehaviorTests
{
    private readonly Mock<IValidator<CreateProjectCommand>> _validator = new(MockBehavior.Strict);

    private ValidationBehavior<CreateProjectCommand, Result<Guid>> CreateSut() => new([_validator.Object]);

    private static Task<ValidationResult> Passes() => Task.FromResult(new ValidationResult());

    private static Task<ValidationResult> Fails(string propertyName, string message) =>
        Task.FromResult(new ValidationResult([new ValidationFailure(propertyName, message)]));

    private sealed class PlainNameValidator : AbstractValidator<CreateProjectCommand>
    {
        public PlainNameValidator() => RuleFor(command => command.Name).NotEmpty();
    }

    [Fact]
    public async Task Handle_returns_the_first_error_and_never_calls_the_handler()
    {
        _validator
            .Setup(validator => validator.ValidateAsync(
                It.IsAny<IValidationContext>(), It.IsAny<CancellationToken>()))
            .Returns(Fails("Name", "Project name must not be blank."));
        var handlerCalled = false;

        var response = await CreateSut().Handle(
            new CreateProjectCommand(" ", null),
            _ =>
            {
                handlerCalled = true;
                return Task.FromResult<Result<Guid>>(Guid.NewGuid());
            },
            CancellationToken.None);

        Assert.False(response.IsSuccess);
        Assert.Equal(ErrorType.Validation, response.Error!.Type);
        Assert.Equal("CreateProjectCommand.Name", response.Error.Code);
        Assert.Equal("Project name must not be blank.", response.Error.Message);
        Assert.False(handlerCalled);
    }

    [Fact]
    public async Task Handle_continues_to_the_handler_when_no_validator_reports_an_error()
    {
        _validator
            .Setup(validator => validator.ValidateAsync(
                It.IsAny<IValidationContext>(), It.IsAny<CancellationToken>()))
            .Returns(Passes());
        var id = Guid.NewGuid();

        var response = await CreateSut().Handle(
            new CreateProjectCommand("A", null),
            _ => Task.FromResult<Result<Guid>>(id),
            CancellationToken.None);

        Assert.True(response.IsSuccess);
        Assert.Equal(id, response.Value);
        _validator.Verify(
            validator => validator.ValidateAsync(
                It.IsAny<IValidationContext>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Handle_returns_a_failed_non_generic_result()
    {
        var validator = new Mock<IValidator<UpdateProjectCommand>>(MockBehavior.Strict);
        validator
            .Setup(inner => inner.ValidateAsync(
                It.IsAny<IValidationContext>(), It.IsAny<CancellationToken>()))
            .Returns(Fails("ExpectedRowVersion", "If-Match is required."));
        var behavior = new ValidationBehavior<UpdateProjectCommand, Result>([validator.Object]);

        var response = await behavior.Handle(
            new UpdateProjectCommand(Guid.NewGuid(), "A", null, null),
            _ => Task.FromResult(Result.Success()),
            CancellationToken.None);

        Assert.False(response.IsSuccess);
        Assert.Equal(ErrorType.Validation, response.Error!.Type);
        Assert.Equal("UpdateProjectCommand.ExpectedRowVersion", response.Error.Code);
    }

    [Fact]
    public async Task Handle_forwards_the_cancellation_token_to_the_handler()
    {
        using var cts = new CancellationTokenSource();
        _validator
            .Setup(validator => validator.ValidateAsync(
                It.IsAny<IValidationContext>(), It.IsAny<CancellationToken>()))
            .Returns(Passes());
        CancellationToken received = default;

        var response = await CreateSut().Handle(
            new CreateProjectCommand("A", null),
            token =>
            {
                received = token;
                return Task.FromResult<Result<Guid>>(Guid.NewGuid());
            },
            cts.Token);

        Assert.True(response.IsSuccess);
        Assert.Equal(cts.Token, received);
    }

    [Fact]
    public async Task Handle_skips_validation_and_calls_the_handler_when_no_validator_is_registered()
    {
        var behavior = new ValidationBehavior<CreateProjectCommand, Result<Guid>>([]);
        var id = Guid.NewGuid();

        var response = await behavior.Handle(
            new CreateProjectCommand("A", null),
            _ => Task.FromResult<Result<Guid>>(id),
            CancellationToken.None);

        Assert.True(response.IsSuccess);
        Assert.Equal(id, response.Value);
    }

    [Fact]
    public async Task Handle_replaces_the_default_fluent_validator_code_with_the_request_convention()
    {
        var behavior = new ValidationBehavior<CreateProjectCommand, Result<Guid>>([new PlainNameValidator()]);
        var handlerCalled = false;

        var response = await behavior.Handle(
            new CreateProjectCommand(null, null),
            _ =>
            {
                handlerCalled = true;
                return Task.FromResult<Result<Guid>>(Guid.NewGuid());
            },
            CancellationToken.None);

        Assert.False(response.IsSuccess);
        Assert.Equal(ErrorType.Validation, response.Error!.Type);
        Assert.Equal("CreateProjectCommand.Name", response.Error.Code);
        Assert.False(handlerCalled);
    }

    [Fact]
    public async Task Handle_preserves_the_declared_stable_error_code()
    {
        var behavior = new ValidationBehavior<GetProjectsQuery, Result<PagedResult<ProjectDto>>>(
            [new GetProjectsQueryValidator()]);
        var handlerCalled = false;

        var response = await behavior.Handle(
            new GetProjectsQuery(-1, 101),
            _ =>
            {
                handlerCalled = true;
                return Task.FromResult<Result<PagedResult<ProjectDto>>>(
                    new PagedResult<ProjectDto>([], 0, 20, 0));
            },
            CancellationToken.None);

        Assert.False(response.IsSuccess);
        Assert.Equal(ErrorType.Validation, response.Error!.Type);
        Assert.Equal("paging.offset.invalid", response.Error.Code);
        Assert.False(handlerCalled);
    }

    [Fact]
    public async Task Handle_runs_a_real_validator_and_keeps_the_typed_precondition_error()
    {
        var behavior = new ValidationBehavior<DeleteProjectCommand, Result>([new DeleteProjectCommandValidator()]);
        var handlerCalled = false;

        var response = await behavior.Handle(
            new DeleteProjectCommand(Guid.NewGuid(), null),
            _ =>
            {
                handlerCalled = true;
                return Task.FromResult(Result.Success());
            },
            CancellationToken.None);

        Assert.False(response.IsSuccess);
        Assert.Equal(ErrorType.PreconditionRequired, response.Error!.Type);
        Assert.Equal("project.if_match.required", response.Error.Code);
        Assert.Equal("If-Match is required.", response.Error.Message);
        Assert.False(handlerCalled);
    }

    [Fact]
    public async Task Handle_rejects_an_invalid_auth_request_before_the_account_service_runs()
    {
        var behavior = new ValidationBehavior<Register, Result>([new RegisterValidator()]);
        var handlerCalled = false;

        var response = await behavior.Handle(
            new Register { Email = "invalid", DisplayName = "Sam", Password = "Strong!Password1" },
            _ =>
            {
                handlerCalled = true;
                return Task.FromResult(Result.Success());
            },
            CancellationToken.None);

        Assert.False(response.IsSuccess);
        Assert.Equal(ErrorType.Validation, response.Error!.Type);
        Assert.Equal("auth.invalid_request", response.Error.Code);
        Assert.False(handlerCalled);
    }
}
