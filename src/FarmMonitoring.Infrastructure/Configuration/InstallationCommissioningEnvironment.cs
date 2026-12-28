using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace FarmMonitoring.Infrastructure;

/// <summary>Environment boundary only. Installation, identity and live session checks still apply.</summary>
public static class InstallationCommissioningEnvironment
{
    public static bool AllowsInstallationGroundTests(this IHostEnvironment? environment) =>
        environment is not null && (environment.IsDevelopment() || environment.IsEnvironment("Testing"));

    public static bool AllowsInventorySample(this IHostEnvironment? environment, IConfiguration? settings, int jobId)
    {
        if (jobId <= 0 || environment is null || settings is null) return false;
        if (environment.IsEnvironment("Testing"))
            return settings["TestFixture:SimulationJobId"] == jobId.ToString(System.Globalization.CultureInfo.InvariantCulture) &&
                settings["TestFixture:InventorySample"] == "true";
        return environment.IsDevelopment() && bool.TryParse(settings["InstallationSimulation:Enabled"], out var enabled) && enabled;
    }

    public static bool AllowsSampleJob(this IHostEnvironment? environment, IConfiguration? settings, int? jobId,
        bool payment = false)
    {
        if (jobId is not > 0 || environment is null || settings is null) return false;
        var expected = jobId.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        // A developer's local .env must never opt a test host into payment.
        if (environment.IsEnvironment("Testing"))
            return settings["TestFixture:SimulationJobId"] == expected &&
                (!payment || settings["TestFixture:SimulationPaymentJobId"] == expected);
        // Inventory simulation never enables owner acceptance or real payments.
        if (!payment && settings["InstallationSimulation:Enabled"] is not null)
            return environment.AllowsInventorySample(settings, jobId.Value);
        return environment.IsDevelopment() && settings["InstallationSimulation:JobId"] == expected &&
            (!payment || settings["InstallationSimulation:PaymentJobId"] == expected);
    }
}
