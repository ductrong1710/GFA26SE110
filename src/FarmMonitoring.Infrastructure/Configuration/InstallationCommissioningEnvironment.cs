using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace FarmMonitoring.Infrastructure;

/// <summary>Environment boundary only. Installation, identity and live session checks still apply.</summary>
public static class InstallationCommissioningEnvironment
{
    public static bool AllowsInstallationGroundTests(this IHostEnvironment? environment) =>
        environment is not null && (environment.IsDevelopment() || environment.IsEnvironment("Testing"));

    public static bool AllowsSampleJob(this IHostEnvironment? environment, IConfiguration? settings, int? jobId,
        bool payment = false)
    {
        if (jobId is not > 0 || environment is null || settings is null) return false;
        var expected = jobId.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        // A developer's local .env must never opt a test host into payment.
        if (environment.IsEnvironment("Testing"))
            return settings["TestFixture:SimulationJobId"] == expected &&
                (!payment || settings["TestFixture:SimulationPaymentJobId"] == expected);
        if (!environment.IsDevelopment()) return false;
        if (!payment && settings["InstallationSimulation:JobIds"]?.Split(',', StringSplitOptions.TrimEntries)
                .Contains(expected, StringComparer.Ordinal) == true) return true;
        return settings["InstallationSimulation:JobId"] == expected &&
            (!payment || settings["InstallationSimulation:PaymentJobId"] == expected);
    }
}
