using TaskFlow.Domain.Common;

namespace TaskFlow.Domain.Audit;

/// <summary>
/// Immutable, append-only security audit record. Rows are never updated or deleted: an application
/// interceptor rejects modifications and a database trigger enforces the same invariant.
/// </summary>
public sealed class AuditLog
{
    public const int ActionMaxLength = 100;
    public const int ResourceTypeMaxLength = 64;
    public const int ResourceIdMaxLength = 128;
    public const int OutcomeMaxLength = 16;
    public const int TraceIdMaxLength = 64;

    private const string EmptyTraceId = "none";

    private AuditLog()
    {
        Action = string.Empty;
        ResourceType = string.Empty;
        ResourceId = string.Empty;
        Outcome = string.Empty;
        TraceId = EmptyTraceId;
    }

    private AuditLog(
        Guid? actorId,
        string action,
        string resourceType,
        string resourceId,
        string outcome,
        DateTimeOffset occurredAtUtc,
        string traceId)
    {
        ActorId = actorId;
        Action = action;
        ResourceType = resourceType;
        ResourceId = resourceId;
        Outcome = outcome;
        OccurredAtUtc = occurredAtUtc;
        TraceId = traceId;
    }

    public long Id { get; private set; }

    public Guid? ActorId { get; private set; }

    public string Action { get; private set; }

    public string ResourceType { get; private set; }

    public string ResourceId { get; private set; }

    public string Outcome { get; private set; }

    public DateTimeOffset OccurredAtUtc { get; private set; }

    public string TraceId { get; private set; }

    public static AuditLog Create(
        Guid? actorId,
        string action,
        string resourceType,
        string resourceId,
        string outcome,
        DateTimeOffset occurredAtUtc,
        string? traceId)
    {
        if (occurredAtUtc.Offset != TimeSpan.Zero)
        {
            throw new DomainException("audit.occurred_at", "The audit timestamp must be in UTC.");
        }

        var normalizedAction = RequireText(action, "audit.action", ActionMaxLength);
        var normalizedResourceType = RequireText(resourceType, "audit.resource_type", ResourceTypeMaxLength);
        var normalizedResourceId = RequireText(resourceId, "audit.resource_id", ResourceIdMaxLength);
        var normalizedOutcome = RequireText(outcome, "audit.outcome", OutcomeMaxLength);

        var normalizedTraceId = string.IsNullOrWhiteSpace(traceId) ? EmptyTraceId : traceId.Trim();
        if (normalizedTraceId.Length > TraceIdMaxLength)
        {
            throw new DomainException("audit.trace_id", $"The trace id must be at most {TraceIdMaxLength} characters.");
        }

        return new AuditLog(
            actorId,
            normalizedAction,
            normalizedResourceType,
            normalizedResourceId,
            normalizedOutcome,
            occurredAtUtc,
            normalizedTraceId);
    }

    private static string RequireText(string? value, string code, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new DomainException(code, "The value is required.");
        }

        var trimmed = value.Trim();
        if (trimmed.Length > maxLength)
        {
            throw new DomainException(code, $"The value must be at most {maxLength} characters.");
        }

        return trimmed;
    }
}
