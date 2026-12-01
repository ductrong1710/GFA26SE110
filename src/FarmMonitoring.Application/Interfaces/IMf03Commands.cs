namespace FarmMonitoring.Application.Interfaces;
public sealed record Mf03CommandResult(string Json, int StatusCode, string Reference);
public interface IMf03Commands
{
    Task<Mf03CommandResult> RunAsync(int actor, string operation, string key, string hash,
        Func<Task<Mf03CommandResult>> execute, Func<string, Task<Mf03CommandResult>> replay, CancellationToken ct);
}
