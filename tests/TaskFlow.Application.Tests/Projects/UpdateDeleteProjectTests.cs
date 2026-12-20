using TaskFlow.Application.Abstractions;
using TaskFlow.Application.Common;
using TaskFlow.Application.Projects;
using TaskFlow.Domain.Projects;

namespace TaskFlow.Application.Tests.Projects;

public class UpdateDeleteProjectTests
{
    private static readonly DateTimeOffset Now = new(2025, 5, 6, 7, 8, 9, TimeSpan.Zero);
    private static readonly byte[] Version = [1, 2, 3];

    private readonly FakeProjectRepository _repository = new();
    private readonly FakeUnitOfWork _unitOfWork = new();

    private ProjectService CreateSut() => new(_repository, _unitOfWork, new FixedTimeProvider(Now));

    private Project Seed()
    {
        var project = Project.Create(Guid.NewGuid(), "Old", "old", Now);
        _repository.Items.Add(project);
        return project;
    }

    [Fact]
    public async Task Update_replaces_fields_and_passes_expected_version()
    {
        var project = Seed();

        var result = await CreateSut().UpdateAsync(project.Id, " New ", null, Version, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal("New", project.Name.Value);
        Assert.Null(project.Description);
        Assert.Equal(Version, Assert.Single(_repository.ExpectedVersions).RowVersion);
        Assert.Equal(1, _unitOfWork.SaveCount);
    }

    [Fact]
    public async Task Update_of_missing_project_is_not_found()
    {
        var result = await CreateSut().UpdateAsync(Guid.NewGuid(), "A", null, Version, CancellationToken.None);

        Assert.Equal(ErrorType.NotFound, result.Error!.Type);
        Assert.Equal(0, _unitOfWork.SaveCount);
    }

    [Fact]
    public async Task Update_with_blank_name_fails_without_saving_or_changing()
    {
        var project = Seed();

        var result = await CreateSut().UpdateAsync(project.Id, " ", "x", Version, CancellationToken.None);

        Assert.Equal(ErrorType.Validation, result.Error!.Type);
        Assert.Equal("Old", project.Name.Value);
        Assert.Equal(0, _unitOfWork.SaveCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Update_without_version_is_precondition_required(bool empty)
    {
        var project = Seed();

        var result = await CreateSut().UpdateAsync(
            project.Id, "A", null, empty ? [] : null, CancellationToken.None);

        Assert.Equal("project.if_match.required", result.Error!.Code);
        Assert.Equal(0, _unitOfWork.SaveCount);
    }

    [Fact]
    public async Task Update_with_stale_version_maps_concurrency_conflict()
    {
        var project = Seed();
        _unitOfWork.ThrowOnSave = new ConcurrencyConflictException();

        var result = await CreateSut().UpdateAsync(project.Id, "A", null, Version, CancellationToken.None);

        Assert.Equal(ErrorType.PreconditionFailed, result.Error!.Type);
        Assert.Equal("project.version_mismatch", result.Error.Code);
    }

    [Fact]
    public async Task Delete_removes_project()
    {
        var project = Seed();

        var result = await CreateSut().DeleteAsync(project.Id, Version, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Empty(_repository.Items);
        Assert.Equal(1, _unitOfWork.SaveCount);
    }

    [Fact]
    public async Task Delete_of_missing_project_is_not_found()
    {
        var result = await CreateSut().DeleteAsync(Guid.NewGuid(), Version, CancellationToken.None);

        Assert.Equal(ErrorType.NotFound, result.Error!.Type);
        Assert.Equal(0, _unitOfWork.SaveCount);
    }

    [Fact]
    public async Task Delete_without_version_is_precondition_required()
    {
        var project = Seed();

        var result = await CreateSut().DeleteAsync(project.Id, null, CancellationToken.None);

        Assert.Equal("project.if_match.required", result.Error!.Code);
        Assert.Single(_repository.Items);
    }

    [Fact]
    public async Task Delete_with_stale_version_maps_concurrency_conflict()
    {
        var project = Seed();
        _unitOfWork.ThrowOnSave = new ConcurrencyConflictException();

        var result = await CreateSut().DeleteAsync(project.Id, Version, CancellationToken.None);

        Assert.Equal("project.version_mismatch", result.Error!.Code);
    }
}
