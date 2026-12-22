namespace TaskFlow.Application.Abstractions;

/// <summary>
/// Transaction-scoped application lock. Use cases that read mutable membership/task state and then write
/// acquire the project lock inside the same transaction so the decision and the write are serialized.
/// </summary>
public interface IDatabaseLock
{
    Task AcquireAsync(string resource, CancellationToken cancellationToken);
}
