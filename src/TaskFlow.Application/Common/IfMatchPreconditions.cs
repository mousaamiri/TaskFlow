using System.Diagnostics.CodeAnalysis;

namespace TaskFlow.Application.Common;

/// <summary>Shared If-Match precondition check with a caller-supplied stable error code.</summary>
internal static class IfMatchPreconditions
{
    internal static Error Missing(string code) =>
        Error.PreconditionRequired(code, "If-Match is required.");

    internal static bool TryGet(
        byte[]? expectedRowVersion,
        string missingCode,
        [NotNullWhen(true)] out byte[]? rowVersion,
        [NotNullWhen(false)] out Error? error)
    {
        if (expectedRowVersion is null || expectedRowVersion.Length == 0)
        {
            rowVersion = null;
            error = Missing(missingCode);
            return false;
        }

        rowVersion = expectedRowVersion;
        error = null;
        return true;
    }
}
