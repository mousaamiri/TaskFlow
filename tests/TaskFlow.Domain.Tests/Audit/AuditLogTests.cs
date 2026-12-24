using TaskFlow.Domain.Audit;
using TaskFlow.Domain.Common;

namespace TaskFlow.Domain.Tests.Audit;

public class AuditLogTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
    private static readonly Guid ActorId = Guid.NewGuid();

    private static AuditLog CreateValid(string? traceId = "trace-1") =>
        AuditLog.Create(ActorId, "auth.login", "User", ActorId.ToString(), "success", Now, traceId);

    [Fact]
    public void Create_sets_initial_state_and_trims_text()
    {
        var log = AuditLog.Create(
            ActorId,
            "  auth.login  ",
            "  User  ",
            "  123  ",
            "  success  ",
            Now,
            "  trace-1  ");

        Assert.Equal(ActorId, log.ActorId);
        Assert.Equal("auth.login", log.Action);
        Assert.Equal("User", log.ResourceType);
        Assert.Equal("123", log.ResourceId);
        Assert.Equal("success", log.Outcome);
        Assert.Equal(Now, log.OccurredAtUtc);
        Assert.Equal("trace-1", log.TraceId);
    }

    [Fact]
    public void Create_allows_a_missing_actor()
    {
        var log = AuditLog.Create(null, "auth.login_failed", "User", "x", "failure", Now, "trace-1");

        Assert.Null(log.ActorId);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_rejects_a_blank_action(string action)
    {
        var error = Assert.Throws<DomainException>(
            () => AuditLog.Create(ActorId, action, "User", "1", "success", Now, "trace"));

        Assert.Equal("audit.action", error.Code);
    }

    [Fact]
    public void Create_rejects_an_over_length_action()
    {
        var error = Assert.Throws<DomainException>(
            () => AuditLog.Create(ActorId, new string('a', AuditLog.ActionMaxLength + 1), "User", "1", "success", Now, "trace"));

        Assert.Equal("audit.action", error.Code);
    }

    [Fact]
    public void Create_rejects_a_blank_resource_type()
    {
        var error = Assert.Throws<DomainException>(
            () => AuditLog.Create(ActorId, "auth.login", "  ", "1", "success", Now, "trace"));

        Assert.Equal("audit.resource_type", error.Code);
    }

    [Fact]
    public void Create_rejects_a_blank_resource_id()
    {
        var error = Assert.Throws<DomainException>(
            () => AuditLog.Create(ActorId, "auth.login", "User", "", "success", Now, "trace"));

        Assert.Equal("audit.resource_id", error.Code);
    }

    [Fact]
    public void Create_rejects_a_blank_outcome()
    {
        var error = Assert.Throws<DomainException>(
            () => AuditLog.Create(ActorId, "auth.login", "User", "1", " ", Now, "trace"));

        Assert.Equal("audit.outcome", error.Code);
    }

    [Fact]
    public void Create_rejects_a_non_utc_timestamp()
    {
        var local = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.FromHours(3));

        var error = Assert.Throws<DomainException>(
            () => AuditLog.Create(ActorId, "auth.login", "User", "1", "success", local, "trace"));

        Assert.Equal("audit.occurred_at", error.Code);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_normalizes_a_missing_trace_id_to_none(string? traceId)
    {
        var log = CreateValid(traceId);

        Assert.Equal("none", log.TraceId);
    }

    [Fact]
    public void Create_rejects_an_over_length_trace_id()
    {
        var error = Assert.Throws<DomainException>(
            () => AuditLog.Create(ActorId, "auth.login", "User", "1", "success", Now, new string('t', AuditLog.TraceIdMaxLength + 1)));

        Assert.Equal("audit.trace_id", error.Code);
    }
}
