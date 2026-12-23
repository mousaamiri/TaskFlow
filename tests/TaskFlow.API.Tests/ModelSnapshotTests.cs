using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TaskFlow.API.Tests.Infrastructure;
using TaskFlow.Infrastructure.Persistence;

namespace TaskFlow.API.Tests;

[Collection(SqlCollection.Name)]
public sealed class ModelSnapshotTests(TaskFlowApiFactory factory)
{
    [Fact]
    public void Model_has_no_pending_changes_against_the_snapshot()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();

        Assert.False(db.Database.HasPendingModelChanges());
    }
}
