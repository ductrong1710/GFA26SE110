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
        bool payment = false, bool inventory = false)
    {
        if (jobId is not > 0 || environment is null || settings is null) return false;
        var expected = jobId.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        // A developer's local .env must never opt a test host into payment.
        if (environment.IsEnvironment("Testing"))
            return settings["TestFixture:SimulationJobId"] == expected &&
                (!payment || settings["TestFixture:SimulationPaymentJobId"] == expected);
        if (!environment.IsDevelopment()) return false;
        var flag = settings["InstallationSimulation:Enabled"];
        if (flag is not null && (!bool.TryParse(flag, out var enabled) || !enabled)) return false;
        if (!payment) return true;
        if (!bool.TryParse(settings["InstallationSimulation:AcceptanceEnabled"], out var accept) || !accept) return false;
        var job = settings["InstallationSimulation:JobId"];
        var pay = settings["InstallationSimulation:PaymentJobId"];
        if (!inventory && job is null && pay is null) return true;
        return job == expected && pay == expected && (!inventory || environment.AllowsInventorySample(settings, jobId.Value));
    }
}
