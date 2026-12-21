namespace TaskFlow.API.Tests.Infrastructure;

/// <summary>
/// All tests that touch the dedicated SQL Server database share one host and run serially, so their
/// migrations never race and the database is reset exactly once per test run.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class SqlCollection : ICollectionFixture<TaskFlowApiFactory>
{
    public const string Name = "SQL";
}
