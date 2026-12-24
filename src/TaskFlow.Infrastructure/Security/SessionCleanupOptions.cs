namespace TaskFlow.Infrastructure.Security;

/// <summary>Non-secret session-cleanup settings bound from the <c>SessionCleanup</c> configuration section.</summary>
public sealed class SessionCleanupOptions
{
    public const string SectionName = "SessionCleanup";

    public bool Enabled { get; set; } = true;

    public int RetentionDays { get; set; } = 30;

    public int IntervalHours { get; set; } = 24;

    public int BatchSize { get; set; } = 500;
}
