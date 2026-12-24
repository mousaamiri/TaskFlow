using Microsoft.Extensions.Options;

namespace TaskFlow.Infrastructure.Security;

internal sealed class SessionCleanupOptionsValidator : IValidateOptions<SessionCleanupOptions>
{
    public const int MinRetentionDays = 0;
    public const int MaxRetentionDays = 3650;
    public const int MinIntervalHours = 1;
    public const int MaxIntervalHours = 168;
    public const int MinBatchSize = 1;
    public const int MaxBatchSize = 5000;

    public ValidateOptionsResult Validate(string? name, SessionCleanupOptions options)
    {
        if (options.RetentionDays < MinRetentionDays || options.RetentionDays > MaxRetentionDays)
        {
            return ValidateOptionsResult.Fail(
                $"SessionCleanup:RetentionDays must be between {MinRetentionDays} and {MaxRetentionDays} days.");
        }

        if (options.IntervalHours < MinIntervalHours || options.IntervalHours > MaxIntervalHours)
        {
            return ValidateOptionsResult.Fail(
                $"SessionCleanup:IntervalHours must be between {MinIntervalHours} and {MaxIntervalHours} hours.");
        }

        if (options.BatchSize < MinBatchSize || options.BatchSize > MaxBatchSize)
        {
            return ValidateOptionsResult.Fail(
                $"SessionCleanup:BatchSize must be between {MinBatchSize} and {MaxBatchSize}.");
        }

        return ValidateOptionsResult.Success;
    }
}
