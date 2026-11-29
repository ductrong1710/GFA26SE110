namespace FarmMonitoring.Domain.Constants;

public static class GatewayTypes
{
    public const string Uav = "UAV_GATEWAY";
    public const string Sensor = "SENSOR_GATEWAY";

    public static bool IsSupported(string? value) => value is Uav or Sensor;
}
