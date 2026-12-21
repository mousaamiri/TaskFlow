using TaskFlow.Domain.Common;

namespace TaskFlow.Domain.Users;

public sealed class UserProfile
{
    public Guid UserId { get; private set; }
    public string DisplayName { get; private set; } = null!;
    public string? Department { get; private set; }

    private UserProfile() { }

    public static UserProfile Create(Guid userId, string displayName, string? department)
    {
        if (userId == Guid.Empty)
        {
            throw new DomainException("profile.user_id", "A user is required.");
        }
        if (string.IsNullOrWhiteSpace(displayName) || displayName.Trim().Length > 100)
        {
            throw new DomainException("profile.display_name", "Enter a name of up to 100 characters.");
        }
        if (department?.Trim().Length > 100)
        {
            throw new DomainException("profile.department", "Department cannot exceed 100 characters.");
        }

        return new UserProfile
        {
            UserId = userId,
            DisplayName = displayName.Trim(),
            Department = string.IsNullOrWhiteSpace(department) ? null : department.Trim(),
        };
    }
}
