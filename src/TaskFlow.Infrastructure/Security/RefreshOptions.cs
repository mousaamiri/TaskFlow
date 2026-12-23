namespace TaskFlow.Infrastructure.Security;

/// <summary>Non-secret refresh-session settings bound from the <c>Refresh</c> configuration section.</summary>
internal sealed class RefreshOptions
{
    public const string SectionName = "Refresh";

    public int FamilyAbsoluteLifetimeDays { get; set; } = 14;
}
