using TaskFlow.API.Tests.Infrastructure;

namespace TaskFlow.API.Tests;

public sealed class TestDatabaseGuardTests
{
    private const string App = "Server=localhost;Database=TaskFlow";
    private const string Test = "Server=localhost;Database=TaskFlow_Tests";

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(App)]
    [InlineData("Server=localhost;Database=TaskFlow_Tests2")]
    [InlineData("Server=localhost;Database=taskflow_tests")]
    [InlineData(Test + ";AttachDbFilename=sample.mdf")]
    [InlineData("not-a-connection")]
    public void Rejects_unsafe_target(string? connection) =>
        Assert.Throws<InvalidOperationException>(() => TestDatabaseGuard.Validate(connection, App));

    [Fact]
    public void Rejects_shared_database() =>
        Assert.Throws<InvalidOperationException>(() => TestDatabaseGuard.Validate(Test, Test));

    [Fact]
    public void Rejects_unexpected_open_database() =>
        Assert.Throws<InvalidOperationException>(() => TestDatabaseGuard.ValidateDatabase("TaskFlow"));

    [Fact]
    public void Accepts_dedicated_database() => TestDatabaseGuard.Validate(Test, App);
}
