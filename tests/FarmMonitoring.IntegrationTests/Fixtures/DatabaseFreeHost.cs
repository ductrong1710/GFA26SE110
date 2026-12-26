using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Hosting;

namespace FarmMonitoring.IntegrationTests;

internal static class DatabaseFreeHost
{
    // These hosts deliberately use an unreachable database to detect unexpected request-time queries.
    public static void SkipDriverPublication(this IWebHostBuilder builder) =>
        builder.ConfigureTestServices(services =>
        {
            var seeder = services.Single(s => s.ServiceType == typeof(IHostedService) &&
                s.ImplementationType == typeof(OfficialDriverSeeder));
            services.Remove(seeder);
        });
}
