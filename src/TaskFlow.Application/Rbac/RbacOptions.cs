namespace TaskFlow.Application.Rbac;

/// <summary>
/// Validated RBAC configuration. The default maximum grant lifetime is deliberately conservative and can be
/// overridden through configuration (<c>Rbac:MaxGrantLifetimeDays</c>) without touching code.
/// </summary>
public sealed record RbacOptions(int MaxGrantLifetimeDays)
{
    public const int DefaultMaxGrantLifetimeDays = 30;
    public const int MinMaxGrantLifetimeDays = 1;
    public const int MaxMaxGrantLifetimeDays = 365;

    public TimeSpan MaxGrantLifetime => TimeSpan.FromDays(MaxGrantLifetimeDays);
}
