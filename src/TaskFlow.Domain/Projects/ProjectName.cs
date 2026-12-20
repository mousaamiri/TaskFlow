using TaskFlow.Domain.Common;

namespace TaskFlow.Domain.Projects;

/// <summary>Value object guaranteeing a trimmed name of 1..150 characters.</summary>
public sealed record ProjectName
{
    public const int MaxLength = 150;

    private ProjectName(string value)
    {
        Value = value;
    }

    public string Value { get; }

    public static ProjectName Create(string? raw)
    {
        var trimmed = raw?.Trim();

        if (string.IsNullOrEmpty(trimmed))
        {
            throw new DomainException("project.name.empty", "Project name must not be blank.");
        }

        if (trimmed.Length > MaxLength)
        {
            throw new DomainException(
                "project.name.too_long",
                $"Project name must not exceed {MaxLength} characters.");
        }

        return new ProjectName(trimmed);
    }

    public override string ToString() => Value;
}
