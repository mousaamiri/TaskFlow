using TaskFlow.Domain.Common;

namespace TaskFlow.Domain.Rbac;

/// <summary>
/// A stable, canonical capability code (for example <c>Projects.Create</c>). The catalog of codes lives in
/// the Application layer; this entity only guarantees the persisted shape of a permission row.
/// </summary>
public sealed class Permission
{
    public const int MaxCodeLength = 100;
    public const int MaxDescriptionLength = 500;

    // Required by EF Core.
    private Permission()
    {
        Code = null!;
        Description = null!;
    }

    private Permission(Guid id, string code, string description)
    {
        Id = id;
        Code = code;
        Description = description;
    }

    public Guid Id { get; private set; }

    public string Code { get; private set; }

    public string Description { get; private set; }

    public static Permission Create(Guid id, string? code, string? description)
    {
        if (id == Guid.Empty)
        {
            throw new DomainException("permission.id.empty", "Permission id must not be empty.");
        }

        var trimmedCode = code?.Trim();
        if (string.IsNullOrEmpty(trimmedCode))
        {
            throw new DomainException("permission.code.empty", "Permission code must not be blank.");
        }

        if (trimmedCode.Length > MaxCodeLength)
        {
            throw new DomainException(
                "permission.code.too_long",
                $"Permission code must not exceed {MaxCodeLength} characters.");
        }

        var trimmedDescription = description?.Trim();
        if (string.IsNullOrEmpty(trimmedDescription))
        {
            throw new DomainException("permission.description.empty", "Permission description must not be blank.");
        }

        if (trimmedDescription.Length > MaxDescriptionLength)
        {
            throw new DomainException(
                "permission.description.too_long",
                $"Permission description must not exceed {MaxDescriptionLength} characters.");
        }

        return new Permission(id, trimmedCode, trimmedDescription);
    }
}
