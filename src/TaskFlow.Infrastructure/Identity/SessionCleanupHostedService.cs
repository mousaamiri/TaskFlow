using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TaskFlow.Infrastructure.Security;

namespace TaskFlow.Infrastructure.Identity;

/// <summary>
/// Runs <see cref="ISessionCleanupService"/> once immediately on start and then on the configured interval,
/// using <see cref="TimeProvider"/> so tests can control the clock. A failed run is logged and swallowed so a
/// transient database error never terminates the host; there is no tight retry loop.
/// </summary>
public sealed class SessionCleanupHostedService(
    IServiceScopeFactory scopeFactory,
    IOptions<SessionCleanupOptions> options,
    TimeProvider timeProvider,
    IHostEnvironment environment,
    ILogger<SessionCleanupHostedService> logger) : BackgroundService
{
    private int _completedRuns;

    public int CompletedRuns => Volatile.Read(ref _completedRuns);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (options.Value.Enabled)
                {
                    using var scope = scopeFactory.CreateScope();
                    var service = scope.ServiceProvider.GetRequiredService<ISessionCleanupService>();
                    await service.RunOnceAsync(stoppingToken);
                    Interlocked.Increment(ref _completedRuns);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                if (environment.IsProduction())
                {
                    logger.LogError(
                        "Session cleanup run failed; the host keeps running. ExceptionType={ExceptionType}",
                        ex.GetType().Name);
                }
                else
                {
                    logger.LogError(ex, "Session cleanup run failed; the host keeps running.");
                }
            }

            try
            {
                await Task.Delay(
                    TimeSpan.FromHours(Math.Max(1, options.Value.IntervalHours)),
                    timeProvider,
                    stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}
