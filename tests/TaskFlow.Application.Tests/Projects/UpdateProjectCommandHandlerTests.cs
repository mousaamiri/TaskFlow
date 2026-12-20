using Moq;
using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Common;
using TaskFlow.Application.Projects.Commands.UpdateProject;
using TaskFlow.Domain.Projects;

namespace TaskFlow.Application.Tests.Projects;

public class UpdateProjectCommandHandlerTests
{
    private static readonly DateTimeOffset Now = new(2025, 5, 6, 7, 8, 9, TimeSpan.Zero);
    private static readonly byte[] Version = [1, 2, 3];

    private readonly Mock<IProjectRepository> _repository = new(MockBehavior.Strict);

    private UpdateProjectCommandHandler CreateSut() => new(_repository.Object);

    private Project Seed(Guid id)
    {
        var project = Project.Create(id, "Old", "old", Now);
        _repository
            .Setup(repository => repository.GetByIdAsync(id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(project);

        return project;
    }

    [Fact]
    public async Task Handle_replaces_the_editable_fields_and_stamps_the_expected_version()
    {
        var id = Guid.NewGuid();
        var project = Seed(id);
        _repository.Setup(repository => repository.SetExpectedRowVersion(project, Version));

        var result = await CreateSut().Handle(
            new UpdateProjectCommand(id, " New ", null, Version),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal("New", project.Name.Value);
        Assert.Null(project.Description);
        _repository.Verify(repository => repository.SetExpectedRowVersion(project, Version), Times.Once);
    }

    [Fact]
    public async Task Handle_of_a_missing_project_reports_not_found_without_stamping_a_version()
    {
        var id = Guid.NewGuid();
        _repository
            .Setup(repository => repository.GetByIdAsync(id, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Project?)null);

        var result = await CreateSut().Handle(new UpdateProjectCommand(id, "A", null, Version), CancellationToken.None);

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
            new UpdateProjectCommand(Guid.NewGuid(), "A", null, empty ? [] : null),
            CancellationToken.None);

        Assert.Equal(ErrorType.PreconditionRequired, result.Error!.Type);
        Assert.Equal("project.if_match.required", result.Error.Code);
        _repository.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Handle_rejects_a_blank_name_and_leaves_the_project_unchanged()
    {
        var id = Guid.NewGuid();
        var project = Seed(id);

        var result = await CreateSut().Handle(new UpdateProjectCommand(id, " ", "x", Version), CancellationToken.None);

        Assert.Equal(ErrorType.Validation, result.Error!.Type);
        Assert.Equal("Old", project.Name.Value);
        Assert.Equal("old", project.Description);
        _repository.Verify(repository => repository.GetByIdAsync(id, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_rejects_a_description_longer_than_the_domain_limit()
    {
        var id = Guid.NewGuid();
        var project = Seed(id);

        var result = await CreateSut().Handle(
            new UpdateProjectCommand(id, "A", new string('d', 2001), Version),
            CancellationToken.None);

        Assert.Equal("project.description.too_long", result.Error!.Code);
        Assert.Equal("Old", project.Name.Value);
    }
}
