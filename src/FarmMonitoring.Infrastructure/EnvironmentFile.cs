using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.EnvironmentVariables;
using Microsoft.Extensions.Configuration.Memory;

namespace FarmMonitoring.Infrastructure;

public static class EnvironmentFile
{
    public static string? FindApiDirectory()
    {
        foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
            {
                foreach (var candidate in new[] { dir.FullName, Path.Combine(dir.FullName, "src", "FarmMonitoring.Api"), Path.Combine(dir.FullName, "FarmMonitoring.Api") })
                    if (File.Exists(Path.Combine(candidate, "FarmMonitoring.Api.csproj"))) return candidate;
            }
        }
        return null;
    }

    public static Dictionary<string, string?> Read(string? apiDirectory)
    {
        // In a checkout the file sits beside the solution. In a publish it sits beside the API assembly.
        var root = apiDirectory == null ? AppContext.BaseDirectory : Path.Combine(apiDirectory, "..", "..");
        var path = Path.Combine(root, ".env");
        var values = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(path)) return values;

        var number = 0;
        foreach (var raw in File.ReadLines(path))
        {
            number++;
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var split = line.IndexOf('=');
            if (split < 1 || !System.Text.RegularExpressions.Regex.IsMatch(line[..split].Trim(), @"^[A-Za-z_][A-Za-z0-9_]*$"))
                throw new InvalidOperationException($"Invalid .env entry at line {number}. Expected NAME=value.");
            var key = line[..split].Trim().Replace("__", ":");
            var value = line[(split + 1)..].Trim();
            if (value.Length > 0 && value[0] is '\'' or '"')
            {
                if (value.Length < 2 || value[^1] != value[0])
                    throw new InvalidOperationException($"Unclosed quote in .env at line {number}.");
                value = value[1..^1];
            }
            // Empty template entries leave existing Development user secrets available.
            if (value.Length > 0) values[key] = value;
        }
        return values;
    }

    public static void AddTo(ConfigurationManager configuration, Dictionary<string, string?> values)
    {
        if (values.Count == 0) return;
        var sources = configuration.Sources;
        var index = sources.ToList().FindIndex(s => s is EnvironmentVariablesConfigurationSource { Prefix: null or "" });
        configuration.Sources.Insert(index < 0 ? sources.Count : index, new MemoryConfigurationSource { InitialData = values });
    }
}
