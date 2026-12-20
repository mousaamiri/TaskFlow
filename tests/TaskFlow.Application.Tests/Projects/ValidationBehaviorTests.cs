using Moq;
using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Behaviors;
using TaskFlow.Application.Common;
using TaskFlow.Application.Projects.Commands.CreateProject;
using TaskFlow.Application.Projects.Commands.UpdateProject;

namespace TaskFlow.Application.Tests.Projects;

public class ValidationBehaviorTests
{
    private readonly Mock<IValidator<CreateProjectCommand>> _validator = new(MockBehavior.Strict);

    private ValidationBehavior<CreateProjectCommand, Result<Guid>> CreateSut() => new([_validator.Object]);

    [Fact]
    public async Task Handle_returns_the_error_and_never_calls_the_handler()
    {
        _validator
            .Setup(validator => validator.Validate(It.IsAny<CreateProjectCommand>()))
            .Returns([Error.Validation("project.name.empty", "Project name must not be blank.")]);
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
        Assert.Equal("project.name.empty", response.Error.Code);
        Assert.False(handlerCalled);
    }

    [Fact]
    public async Task Handle_continues_to_the_handler_when_no_validator_reports_an_error()
    {
        _validator
            .Setup(validator => validator.Validate(It.IsAny<CreateProjectCommand>()))
            .Returns([]);
        var id = Guid.NewGuid();

        var response = await CreateSut().Handle(
            new CreateProjectCommand("A", null),
            _ => Task.FromResult<Result<Guid>>(id),
            CancellationToken.None);

        Assert.True(response.IsSuccess);
        Assert.Equal(id, response.Value);
        _validator.Verify(validator => validator.Validate(It.IsAny<CreateProjectCommand>()), Times.Once);
    }

    [Fact]
    public async Task Handle_returns_a_failed_non_generic_result()
    {
        var validator = new Mock<IValidator<UpdateProjectCommand>>(MockBehavior.Strict);
        validator
            .Setup(inner => inner.Validate(It.IsAny<UpdateProjectCommand>()))
            .Returns([Error.PreconditionRequired("project.if_match.required", "If-Match is required.")]);
        var behavior = new ValidationBehavior<UpdateProjectCommand, Result>([validator.Object]);

        var response = await behavior.Handle(
            new UpdateProjectCommand(Guid.NewGuid(), "A", null, null),
            _ => Task.FromResult(Result.Success()),
            CancellationToken.None);

        Assert.False(response.IsSuccess);
        Assert.Equal(ErrorType.PreconditionRequired, response.Error!.Type);
        Assert.Equal("project.if_match.required", response.Error.Code);
    }

    [Fact]
    public async Task Handle_forwards_the_cancellation_token_to_the_handler()
    {
        using var cts = new CancellationTokenSource();
        _validator
            .Setup(validator => validator.Validate(It.IsAny<CreateProjectCommand>()))
            .Returns([]);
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
}
