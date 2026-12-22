using Moq;
using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Behaviors;
using TaskFlow.Application.Common;
using TaskFlow.Application.Contracts;
using TaskFlow.Application.Projects.Commands.CreateProject;
using TaskFlow.Application.Projects.Commands.UpdateProject;
using TaskFlow.Application.Projects.Queries.GetProjects;

namespace TaskFlow.Application.Tests.Projects;

public class UnitOfWorkBehaviorTests
{
    private readonly Mock<IUnitOfWork> _unitOfWork = new(MockBehavior.Strict);

    public UnitOfWorkBehaviorTests()
    {
        _unitOfWork.SetupGet(unitOfWork => unitOfWork.HasActiveTransaction).Returns(false);
    }

    /// <summary>A write request with no naming convention to prove the behavior detects it by contract.</summary>
    private sealed record RenameProject(string Name) : ICommand;

    /// <summary>A read request that happens to be named like a command and must still never be saved.</summary>
    private sealed record ListProjectsCommand : IQuery<int>;

    private UnitOfWorkBehavior<TRequest, TResponse> CreateSut<TRequest, TResponse>()
        where TRequest : notnull
        where TResponse : Result =>
        new(_unitOfWork.Object);

    [Fact]
    public async Task Handle_saves_once_after_a_command_handler_succeeded()
    {
        _unitOfWork
            .Setup(unitOfWork => unitOfWork.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        var id = Guid.NewGuid();

        var response = await CreateSut<CreateProjectCommand, Result<Guid>>().Handle(
            new CreateProjectCommand("A", null),
            _ => Task.FromResult<Result<Guid>>(id),
            CancellationToken.None);

        Assert.True(response.IsSuccess);
        Assert.Equal(id, response.Value);
        _unitOfWork.Verify(unitOfWork => unitOfWork.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_does_not_save_when_the_handler_returned_a_failure()
    {
        var response = await CreateSut<CreateProjectCommand, Result<Guid>>().Handle(
            new CreateProjectCommand(" ", null),
            _ => Task.FromResult<Result<Guid>>(Error.Validation("project.name.empty", "blank")),
            CancellationToken.None);

        Assert.False(response.IsSuccess);
        Assert.Equal("project.name.empty", response.Error!.Code);
        _unitOfWork.Verify(
            unitOfWork => unitOfWork.SaveChangesAsync(It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Handle_maps_a_concurrency_conflict_to_a_precondition_failure()
    {
        _unitOfWork
            .Setup(unitOfWork => unitOfWork.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ConcurrencyConflictException());

        var response = await CreateSut<UpdateProjectCommand, Result>().Handle(
            new UpdateProjectCommand(Guid.NewGuid(), "A", null, [1]),
            _ => Task.FromResult(Result.Success()),
            CancellationToken.None);

        Assert.False(response.IsSuccess);
        Assert.Equal(ErrorType.PreconditionFailed, response.Error!.Type);
        Assert.Equal("project.version_mismatch", response.Error.Code);
    }

    [Fact]
    public async Task Handle_maps_a_concurrency_conflict_for_a_typed_result_without_invalid_cast()
    {
        _unitOfWork
            .Setup(unitOfWork => unitOfWork.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ConcurrencyConflictException());

        var response = await CreateSut<CreateProjectCommand, Result<Guid>>().Handle(
            new CreateProjectCommand("A", null),
            _ => Task.FromResult<Result<Guid>>(Guid.NewGuid()),
            CancellationToken.None);

        Assert.False(response.IsSuccess);
        Assert.Equal(ErrorType.PreconditionFailed, response.Error!.Type);
        Assert.Equal("project.version_mismatch", response.Error.Code);
    }

    [Fact]
    public async Task Handle_never_saves_a_query()
    {
        var response = await CreateSut<GetProjectsQuery, Result<PagedResult<ProjectDto>>>().Handle(
            new GetProjectsQuery(null, null),
            _ => Task.FromResult<Result<PagedResult<ProjectDto>>>(new PagedResult<ProjectDto>([], 0, 20, 0)),
            CancellationToken.None);

        Assert.True(response.IsSuccess);
        _unitOfWork.Verify(
            unitOfWork => unitOfWork.SaveChangesAsync(It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Handle_saves_a_write_request_whose_name_does_not_end_with_Command()
    {
        _unitOfWork
            .Setup(unitOfWork => unitOfWork.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var response = await CreateSut<RenameProject, Result>().Handle(
            new RenameProject("A"),
            _ => Task.FromResult(Result.Success()),
            CancellationToken.None);

        Assert.True(response.IsSuccess);
        _unitOfWork.Verify(unitOfWork => unitOfWork.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_never_saves_a_read_request_that_is_named_like_a_command()
    {
        var response = await CreateSut<ListProjectsCommand, Result<int>>().Handle(
            new ListProjectsCommand(),
            _ => Task.FromResult<Result<int>>(1),
            CancellationToken.None);

        Assert.True(response.IsSuccess);
        _unitOfWork.Verify(
            unitOfWork => unitOfWork.SaveChangesAsync(It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Handle_forwards_the_cancellation_token_to_the_unit_of_work()
    {
        using var cts = new CancellationTokenSource();
        _unitOfWork.Setup(unitOfWork => unitOfWork.SaveChangesAsync(cts.Token)).Returns(Task.CompletedTask);

        var response = await CreateSut<CreateProjectCommand, Result<Guid>>().Handle(
            new CreateProjectCommand("A", null),
            _ => Task.FromResult<Result<Guid>>(Guid.NewGuid()),
            cts.Token);

        Assert.True(response.IsSuccess);
        _unitOfWork.Verify(unitOfWork => unitOfWork.SaveChangesAsync(cts.Token), Times.Once);
    }

    [Fact]
    public async Task Handle_commits_an_active_transaction_after_saving_a_successful_command()
    {
        _unitOfWork.SetupGet(unitOfWork => unitOfWork.HasActiveTransaction).Returns(true);
        _unitOfWork
            .Setup(unitOfWork => unitOfWork.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _unitOfWork
            .Setup(unitOfWork => unitOfWork.CommitTransactionAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var response = await CreateSut<CreateProjectCommand, Result<Guid>>().Handle(
            new CreateProjectCommand("A", null),
            _ => Task.FromResult<Result<Guid>>(Guid.NewGuid()),
            CancellationToken.None);

        Assert.True(response.IsSuccess);
        _unitOfWork.Verify(unitOfWork => unitOfWork.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        _unitOfWork.Verify(unitOfWork => unitOfWork.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        _unitOfWork.Verify(
            unitOfWork => unitOfWork.RollbackTransactionAsync(It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Handle_rolls_back_an_active_transaction_when_the_handler_returns_a_failure()
    {
        _unitOfWork.SetupGet(unitOfWork => unitOfWork.HasActiveTransaction).Returns(true);
        _unitOfWork
            .Setup(unitOfWork => unitOfWork.RollbackTransactionAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var response = await CreateSut<UpdateProjectCommand, Result>().Handle(
            new UpdateProjectCommand(Guid.NewGuid(), "A", null, [1]),
            _ => Task.FromResult(Result.Failure(Error.Forbidden("resource.forbidden", "forbidden"))),
            CancellationToken.None);

        Assert.False(response.IsSuccess);
        _unitOfWork.Verify(
            unitOfWork => unitOfWork.SaveChangesAsync(It.IsAny<CancellationToken>()),
            Times.Never);
        _unitOfWork.Verify(
            unitOfWork => unitOfWork.RollbackTransactionAsync(It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Handle_rolls_back_an_active_transaction_when_saving_conflicts()
    {
        _unitOfWork.SetupGet(unitOfWork => unitOfWork.HasActiveTransaction).Returns(true);
        _unitOfWork
            .Setup(unitOfWork => unitOfWork.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ConcurrencyConflictException());
        _unitOfWork
            .Setup(unitOfWork => unitOfWork.RollbackTransactionAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var response = await CreateSut<UpdateProjectCommand, Result>().Handle(
            new UpdateProjectCommand(Guid.NewGuid(), "A", null, [1]),
            _ => Task.FromResult(Result.Success()),
            CancellationToken.None);

        Assert.Equal(ErrorType.PreconditionFailed, response.Error!.Type);
        Assert.Equal("project.version_mismatch", response.Error.Code);
        _unitOfWork.Verify(
            unitOfWork => unitOfWork.RollbackTransactionAsync(It.IsAny<CancellationToken>()),
            Times.Once);
    }
}
