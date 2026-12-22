using TaskFlow.Application.Common;

namespace TaskFlow.Application.Abstractions;

/// <summary>
/// Lets a write use case declare the stable error code returned when optimistic concurrency detects a
/// stale version. The unit-of-work behavior owns the mapping so no handler has to catch it.
/// </summary>
public interface IConcurrencyErrorSource
{
    Error ConcurrencyError { get; }
}
