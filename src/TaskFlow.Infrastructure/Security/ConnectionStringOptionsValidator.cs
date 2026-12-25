using Microsoft.Extensions.Options;

namespace TaskFlow.Infrastructure.Security;

/// <summary>
/// Carries the SQL connection string so it can be validated at host start, after every configuration source
/// (appsettings, environment, user secrets, test overrides) has been applied.
/// </summary>
internal sealed class ConnectionStringOptions
{
    public string? TaskFlow { get; set; }
}

internal sealed class ConnectionStringOptionsValidator : IValidateOptions<ConnectionStringOptions>
{
    public ValidateOptionsResult Validate(string? name, ConnectionStringOptions options)
    {
        try
        {
            ConnectionStringGuard.Validate(options.TaskFlow);
            return ValidateOptionsResult.Success;
        }
        catch (InvalidOperationException exception)
        {
            return ValidateOptionsResult.Fail(exception.Message);
        }
    }
}
