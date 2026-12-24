namespace TaskFlow.Application.Abstractions;

/// <summary>
/// One security-audit record. It carries only server-generated identifiers and fixed vocabulary values;
/// secrets, tokens, codes, passwords and free-form user input are never placed here.
/// </summary>
public sealed record AuditEvent(
    Guid? ActorId,
    string Action,
    string ResourceType,
    string ResourceId,
    string Outcome);

/// <summary>
/// Reads the correlation id used by audit records. It prefers the current HTTP request trace, and a caller that
/// runs outside a request (the operational CLI) may set an ambient value. It never returns a secret.
/// </summary>
public interface ITraceContext
{
    string? TraceId { get; }

    /// <summary>
    /// Sets the ambient correlation id for a caller that runs outside an HTTP request. The value is sanitized and
    /// length-limited by the caller and never contains a secret or personal data beyond the operator's own
    /// workstation identity.
    /// </summary>
    void SetAmbientTraceId(string? traceId);
}

/// <summary>
/// Writes security-audit records. <see cref="Add"/> and <see cref="WriteAsync"/> participate in the caller's
/// current unit of work so a successful security change and its audit record commit atomically. Rejected
/// attempts use <see cref="TryWriteIndependentAsync"/> so a rollback of the main operation cannot erase the
/// record of the failed attempt.
/// </summary>
public interface IAuditLogWriter
{
    /// <summary>Adds the record to the current DbContext without saving; the caller's SaveChanges/commit persists it.</summary>
    void Add(AuditEvent auditEvent);

    /// <summary>Adds the record to the current DbContext and saves it inside the caller's transaction, if any.</summary>
    Task WriteAsync(AuditEvent auditEvent, CancellationToken cancellationToken);

    /// <summary>
    /// Writes the record in its own scope and transaction. Returns false (and logs a redacted warning) when the
    /// write fails so the caller's security outcome (for example 401) is never replaced by an audit failure.
    /// </summary>
    Task<bool> TryWriteIndependentAsync(AuditEvent auditEvent, CancellationToken cancellationToken);
}
