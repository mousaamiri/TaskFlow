using TaskFlow.Application.Common;
using TaskFlow.Application.Projects;

namespace TaskFlow.Application.Tests.Projects;

public class CreateProjectTests
{
    private static readonly DateTimeOffset Now = new(2025, 5, 6, 7, 8, 9, TimeSpan.Zero);

    private readonly FakeProjectRepository _repository = new();
    private readonly FakeUnitOfWork _unitOfWork = new();

    private ProjectService CreateSut() => new(_repository, _unitOfWork, new FixedTimeProvider(Now));

    [Fact]
    public async Task Create_saves_project_with_server_supplied_id_and_time()
    {
        var result = await CreateSut().CreateAsync(" Migration ", "Pilot", CancellationToken.None);

        Assert.True(result.IsSuccess);
        var stored = Assert.Single(_repository.Items);
        Assert.Equal(result.Value, stored.Id);
        Assert.NotEqual(Guid.Empty, stored.Id);
        Assert.Equal("Migration", stored.Name.Value);
        Assert.Equal(Now, stored.CreatedAtUtc);
        Assert.Equal(1, _unitOfWork.SaveCount);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Create_with_blank_name_fails_without_saving(string? name)
    {
        var result = await CreateSut().CreateAsync(name, null, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorType.Validation, result.Error!.Type);
        Assert.Equal("project.name.empty", result.Error.Code);
        Assert.Empty(_repository.Items);
        Assert.Equal(0, _unitOfWork.SaveCount);
    }

    [Fact]
    public async Task Create_propagates_cancellation_without_saving()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => CreateSut().CreateAsync("A", null, cts.Token));

        Assert.Equal(0, _unitOfWork.SaveCount);
    }
}
