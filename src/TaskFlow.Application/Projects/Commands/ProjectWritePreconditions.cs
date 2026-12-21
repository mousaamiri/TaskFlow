using System.Diagnostics.CodeAnalysis;
using TaskFlow.Application.Common;

namespace TaskFlow.Application.Projects.Commands;

/// <summary>
/// The request preconditions every project write use case shares. Keeping the rule and its code in one
/// place stops the two writers from drifting apart.
/// </summary>
internal static class ProjectWritePreconditions
{
    internal static readonly Error MissingRowVersion =
        Error.PreconditionRequired("project.if_match.required", "If-Match is required.");

    /// <summary>Returns the failure for a missing If-Match row version, or null when it is present.</summary>
    internal static Error? RequireRowVersion(byte[]? expectedRowVersion) =>
        expectedRowVersion is null || expectedRowVersion.Length == 0
            ? MissingRowVersion
            : null;

    /// <summary>
    /// Applies <see cref="RequireRowVersion"/> and hands the accepted version to the caller, so a handler
    /// never has to suppress nullability on a value that came from a request header.
    /// </summary>
    internal static bool TryGetRowVersion(
        byte[]? expectedRowVersion,
        [NotNullWhen(true)] out byte[]? rowVersion,
        [NotNullWhen(false)] out Error? error)
    {
        error = RequireRowVersion(expectedRowVersion);
        rowVersion = error is null ? expectedRowVersion : null;

        return error is null;
    }
}
