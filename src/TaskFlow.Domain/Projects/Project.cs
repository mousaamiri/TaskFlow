using TaskFlow.Domain.Common;

namespace TaskFlow.Domain.Projects;

public sealed class Project
{
    public const int MaxDescriptionLength = 2000;

    // Required by EF Core.
    private Project()
    {
        Name = null!;
    }

    private Project(Guid id, ProjectName name, string? description, DateTimeOffset createdAtUtc)
    {
        Id = id;
        Name = name;
        Description = description;
        CreatedAtUtc = createdAtUtc;
    }

    public Guid Id { get; private set; }

    public ProjectName Name { get; private set; }

    public string? Description { get; private set; }

    /// <summary>Set once at creation; never modified afterwards.</summary>
    public DateTimeOffset CreatedAtUtc { get; private set; }

    /// <summary>Optimistic concurrency token maintained by the database.</summary>
    public byte[] RowVersion { get; private set; } = [];

    public static Project Create(Guid id, string? name, string? description, DateTimeOffset nowUtc)
    {
        if (id == Guid.Empty)
        {
            throw new DomainException("project.id.empty", "Project id must not be empty.");
        }

        return new Project(id, ProjectName.Create(name), NormalizeDescription(description), nowUtc.ToUniversalTime());
    }

    public void Update(string? name, string? description)
    {
        // Validate everything first so a failure leaves the entity untouched.
        var newName = ProjectName.Create(name);
        var newDescription = NormalizeDescription(description);

        Name = newName;
        Description = newDescription;
    }

    private static string? NormalizeDescription(string? description)
    {
        var trimmed = description?.Trim();

        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        if (trimmed.Length > MaxDescriptionLength)
        {
            throw new DomainException(
                "project.description.too_long",
                $"Project description must not exceed {MaxDescriptionLength} characters.");
        }

        return trimmed;
    }
}
