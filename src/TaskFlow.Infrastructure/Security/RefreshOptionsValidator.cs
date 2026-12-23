using Microsoft.Extensions.Options;

namespace TaskFlow.Infrastructure.Security;

internal sealed class RefreshOptionsValidator : IValidateOptions<RefreshOptions>
{
    public const int MinLifetimeDays = 1;
    public const int MaxLifetimeDays = 30;

    public ValidateOptionsResult Validate(string? name, RefreshOptions options)
    {
        if (options.FamilyAbsoluteLifetimeDays < MinLifetimeDays
            || options.FamilyAbsoluteLifetimeDays > MaxLifetimeDays)
        {
            return ValidateOptionsResult.Fail(
                $"Refresh:FamilyAbsoluteLifetimeDays must be between {MinLifetimeDays} and {MaxLifetimeDays} days.");
        }

        return ValidateOptionsResult.Success;
    }
}
