namespace TaskFlow.Application.Rbac;

/// <summary>
/// Declares the global capability a use case requires. The authorization behavior reads this attribute so
/// the check runs at the Application boundary for both HTTP and non-HTTP callers.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = false)]
public sealed class RequiresPermissionAttribute(string permissionCode) : Attribute
{
    public string PermissionCode { get; } = permissionCode;
}
