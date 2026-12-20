using Moq;
using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Common;
using TaskFlow.Application.Projects.Commands.CreateProject;
using TaskFlow.Domain.Projects;

namespace TaskFlow.Application.Tests.Projects;

public class CreateProjectCommandHandlerTests
{
    private static readonly DateTimeOffset Now = new(2025, 5, 6, 7, 8, 9, TimeSpan.Zero);

    private readonly Mock<IProjectRepository> _repository = new(MockBehavior.Strict);
    private readonly Mock<TimeProvider> _timeProvider = new(MockBehavior.Strict);

    public CreateProjectCommandHandlerTests()
    {
        _timeProvider.Setup(provider => provider.GetUtcNow()).Returns(Now);
    }

    private CreateProjectCommandHandler CreateSut() => new(_repository.Object, _timeProvider.Object);

    [Fact]
    public async Task Handle_adds_a_project_with_the_server_supplied_id_and_time()
    {
        Project? added = null;
        _repository
            .Setup(repository => repository.Add(It.IsAny<Project>()))
            .Callback<Project>(project => added = project);

        var result = await CreateSut().Handle(
            new CreateProjectCommand(" Migration ", "Pilot"),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        var project = Assert.IsType<Project>(added);
        Assert.Equal(result.Value, project.Id);
        Assert.NotEqual(Guid.Empty, project.Id);
        Assert.Equal("Migration", project.Name.Value);
        Assert.Equal("Pilot", project.Description);
        Assert.Equal(Now, project.CreatedAtUtc);
        _repository.Verify(repository => repository.Add(It.IsAny<Project>()), Times.Once);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Handle_rejects_blank_name_without_adding_the_project(string? name)
    {
        var result = await CreateSut().Handle(new CreateProjectCommand(name, null), CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorType.Validation, result.Error!.Type);
        Assert.Equal("project.name.empty", result.Error.Code);
        _repository.Verify(repository => repository.Add(It.IsAny<Project>()), Times.Never);
    }

    [Fact]
    public async Task Handle_rejects_name_longer_than_the_domain_limit()
    {
        var result = await CreateSut().Handle(
            new CreateProjectCommand(new string('a', 151), null),
            CancellationToken.None);

        Assert.Equal("project.name.too_long", result.Error!.Code);
        _repository.Verify(repository => repository.Add(It.IsAny<Project>()), Times.Never);
    }

    [Fact]
    public async Task Handle_rejects_description_longer_than_the_domain_limit()
    {
        var result = await CreateSut().Handle(
            new CreateProjectCommand("A", new string('d', 2001)),
            CancellationToken.None);

        Assert.Equal("project.description.too_long", result.Error!.Code);
        _repository.Verify(repository => repository.Add(It.IsAny<Project>()), Times.Never);
    }
}
