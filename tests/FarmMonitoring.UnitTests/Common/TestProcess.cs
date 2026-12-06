using System.Runtime.CompilerServices;

namespace FarmMonitoring.UnitTests;

internal static class TestProcess
{
    [ModuleInitializer]
    internal static void MarkTestProcess() =>
        Environment.SetEnvironmentVariable("SMARTFARM_AUTOMATED_TEST", "1");
}
