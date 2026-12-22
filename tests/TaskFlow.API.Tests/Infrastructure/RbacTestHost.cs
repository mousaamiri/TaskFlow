using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TaskFlow.Application.Rbac;

namespace TaskFlow.API.Tests.Infrastructure;

/// <summary>
/// Builds a per-test host that keeps the real pipeline (real JWT, real database) but lets a test replace the
/// step-up assurance adapter and, when needed, the clock used for grant expiry decisions. Replacing the clock
/// does not affect JWT lifetime validation, which validates against the real wall clock.
/// </summary>
internal static class RbacTestHost
{
    public static WebApplicationFactory<Program> Create(
        TaskFlowApiFactory factory,
        TestPrivilegedAssurance assurance,
        MutableTimeProvider? clock = null)
    {
        return factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IPrivilegedAssurance>();
                services.AddSingleton<IPrivilegedAssurance>(assurance);
                if (clock is not null)
                {
                    services.RemoveAll<TimeProvider>();
                    services.AddSingleton<TimeProvider>(clock);
                }
            }));
    }
}
