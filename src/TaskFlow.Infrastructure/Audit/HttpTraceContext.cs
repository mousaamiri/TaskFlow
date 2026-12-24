using Microsoft.AspNetCore.Http;
using TaskFlow.Application.Abstractions;

namespace TaskFlow.Infrastructure.Audit;

/// <summary>
/// Correlation id for audit records. It prefers the current HTTP request trace identifier and otherwise falls back
/// to the ambient value a non-HTTP caller sets (the CLI emergency recovery), so now run outside a request still
/// carries an operator trace instead of the placeholder <c>none</c>.
/// </summary>
internal sealed class HttpTraceContext(IHttpContextAccessor accessor) : ITraceContext
{
    private static readonly AsyncLocal<string?> Ambient = new();

    public string? TraceId => accessor.HttpContext?.TraceIdentifier ?? Ambient.Value;

    public void SetAmbientTraceId(string? traceId) => Ambient.Value = traceId;
}
