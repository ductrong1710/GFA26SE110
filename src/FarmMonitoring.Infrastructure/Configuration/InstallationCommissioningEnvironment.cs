using Microsoft.Extensions.Hosting;

namespace FarmMonitoring.Infrastructure;

/// <summary>Environment boundary only. Installation, identity and live session checks still apply.</summary>
public static class InstallationCommissioningEnvironment
{
    public static bool AllowsInstallationGroundTests(this IHostEnvironment? environment) =>
        environment is not null && (environment.IsDevelopment() || environment.IsEnvironment("Testing"));
}
