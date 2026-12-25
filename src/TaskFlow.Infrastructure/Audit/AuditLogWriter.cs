using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TaskFlow.Application.Abstractions;
using TaskFlow.Domain.Audit;
using TaskFlow.Infrastructure.Persistence;

namespace TaskFlow.Infrastructure.Audit;

/// <summary>
/// Writes append-only security audit records. <see cref="Add"/> and <see cref="WriteAsync"/> participate in
/// the caller's current unit of work so a successful security change and its audit record commit atomically.
/// Rejected attempts use an independent scope so a rollback of the main operation cannot erase the record.
/// </summary>
internal sealed class AuditLogWriter(
    TaskFlowDbContext db,
    IServiceScopeFactory scopeFactory,
    ITraceContext traceContext,
    TimeProvider timeProvider,
    IHostEnvironment environment,
    ILogger<AuditLogWriter> logger) : IAuditLogWriter
{
    public void Add(AuditEvent auditEvent)
    {
        ArgumentNullException.ThrowIfNull(auditEvent);
        db.AuditLogs.Add(CreateLog(auditEvent));
    }

    public async Task WriteAsync(AuditEvent auditEvent, CancellationToken cancellationToken)
    {
        Add(auditEvent);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<bool> TryWriteIndependentAsync(AuditEvent auditEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(auditEvent);
        try
        {
            using var scope = scopeFactory.CreateScope();
            var independentDb = scope.ServiceProvider.GetRequiredService<TaskFlowDbContext>();
            independentDb.AuditLogs.Add(CreateLog(auditEvent));
            await independentDb.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (Exception exception)
        {
            if (environment.IsProduction())
            {
                logger.LogWarning(
                    "Independent audit write failed. Action={Action} ResourceType={ResourceType} ExceptionType={ExceptionType}",
                    auditEvent.Action,
                    auditEvent.ResourceType,
                    exception.GetType().Name);
            }
            else
            {
                logger.LogWarning(
                    exception,
                    "Independent audit write failed. Action={Action} ResourceType={ResourceType}",
                    auditEvent.Action,
                    auditEvent.ResourceType);
            }
            return false;
        }
    }

    private AuditLog CreateLog(AuditEvent auditEvent) =>
        AuditLog.Create(
            auditEvent.ActorId,
            auditEvent.Action,
            auditEvent.ResourceType,
            auditEvent.ResourceId,
            auditEvent.Outcome,
            timeProvider.GetUtcNow(),
            traceContext.TraceId);
}
