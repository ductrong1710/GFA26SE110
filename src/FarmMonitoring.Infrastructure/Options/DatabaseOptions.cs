using Npgsql;

namespace FarmMonitoring.Infrastructure.Persistence;

public sealed class DatabaseOptions
{
    public string ConnectionString { get; set; } = "";

    public bool IsTestConnection(bool cluster = false)
    {
        if (!IsValid()) return false;
        var value = new NpgsqlConnectionStringBuilder(ConnectionString);
        return value.Host == "127.0.0.1"
            && (value.Username == "auth_test" && value.Port != 5432 || value.Username == "ci_test")
            && (value.Database == "postgres" || !cluster &&
                value.Database!.StartsWith("farm_auth_tests_", StringComparison.Ordinal));
    }

    public bool IsValid()
    {
        try
        {
            var value = new NpgsqlConnectionStringBuilder(ConnectionString);
            return !string.IsNullOrWhiteSpace(value.Host) && !string.IsNullOrWhiteSpace(value.Database);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}
