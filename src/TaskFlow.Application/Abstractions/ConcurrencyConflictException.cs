namespace TaskFlow.Application.Abstractions;

/// <summary>Raised by persistence when optimistic concurrency detection fails.</summary>
public sealed class ConcurrencyConflictException : Exception
{
    public ConcurrencyConflictException()
        : base("The record was modified or removed by another request.")
    {
    }

    public ConcurrencyConflictException(Exception inner)
        : base("The record was modified or removed by another request.", inner)
    {
    }
}
