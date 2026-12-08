namespace FarmMonitoring.IntegrationTests;

// Separate disposable database so report-specific rentals, notifications and maintenance schedules
// cannot leak into the existing regression fixtures.
[CollectionDefinition("PostgreSQL Report 5", DisableParallelization = true)]
public sealed class Report5Collection : ICollectionFixture<ApiFactory>;
