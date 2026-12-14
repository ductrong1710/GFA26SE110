namespace FarmMonitoring.Application.Features.Installations;

public static class DeviceSetupRules
{
    // Existing installation measurement names versus the ESP manifest vocabulary;
    // this is a protocol alias, never a product/SKU or GPIO mapping.
    public static string Measurement(string code) => code.ToUpperInvariant() switch
    {
        "AIR_TEMPERATURE" => "TEMPERATURE",
        "AIR_HUMIDITY" => "HUMIDITY",
        _ => code.ToUpperInvariant()
    };
}
