namespace TaskFlow.Domain.Common;

/// <summary>Raised when a domain invariant would be violated.</summary>
public sealed class DomainException : Exception
{
    public DomainException(string code, string message)
        : base(message)
    {
        Code = code;
    }

    /// <summary>Stable machine-readable error code.</summary>
    public string Code { get; }
}
