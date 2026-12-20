using Moq;
using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Common;
using TaskFlow.Application.Projects.Commands.DeleteProject;
using TaskFlow.Domain.Projects;

namespace TaskFlow.Application.Tests.Projects;

public class DeleteProjectCommandHandlerTests
{
    private static readonly DateTimeOffset Now = new(2025, 5, 6, 7, 8, 9, TimeSpan.Zero);
    private static readonly byte[] Version = [1, 2, 3];

    private readonly Mock<IProjectRepository> _repository = new(MockBehavior.Strict);

    private DeleteProjectCommandHandler CreateSut() => new(_repository.Object);

    [Fact]
    public async Task Handle_stamps_the_expected_version_and_removes_the_project()
    {
        var id = Guid.NewGuid();
        var project = Project.Create(id, "Old", null, Now);
        _repository
            .Setup(repository => repository.GetByIdAsync(id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(project);
        _repository.Setup(repository => repository.SetExpectedRowVersion(project, Version));
        _repository.Setup(repository => repository.Remove(project));

        var result = await CreateSut().Handle(new DeleteProjectCommand(id, Version), CancellationToken.None);

        Assert.True(result.IsSuccess);
        _repository.Verify(repository => repository.SetExpectedRowVersion(project, Version), Times.Once);
        _repository.Verify(repository => repository.Remove(project), Times.Once);
    }

    [Fact]
    public async Task Handle_of_a_missing_project_reports_not_found_without_touching_the_repository()
    {
        var id = Guid.NewGuid();
        _repository
            .Setup(repository => repository.GetByIdAsync(id, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Project?)null);

        var result = await CreateSut().Handle(new DeleteProjectCommand(id, Version), CancellationToken.None);

        Assert.Equal(ErrorType.NotFound, result.Error!.Type);
        Assert.Equal("project.not_found", result.Error.Code);
        _repository.Verify(repository => repository.GetByIdAsync(id, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Handle_requires_the_row_version_even_when_the_validation_behavior_is_skipped(bool empty)
    {
        var result = await CreateSut().Handle(
            new DeleteProjectCommand(Guid.NewGuid(), empty ? [] : null),
            CancellationToken.None);

        Assert.Equal(ErrorType.PreconditionRequired, result.Error!.Type);
        Assert.Equal("project.if_match.required", result.Error.Code);
        _repository.VerifyNoOtherCalls();
    }
}
