namespace FarmMonitoring.Domain.Constants;

public static class GatewayHardwareTypes
{
    public const string RaspberryPi = "RASPBERRY_PI";
    public const string Esp32 = "ESP32";
    public const string Esp8266 = "ESP8266";
    public const string MobileComputer = "MOBILE_COMPUTER";
    public const string Other = "OTHER";

    public static bool IsSupported(string? value) =>
        value is RaspberryPi or Esp32 or Esp8266 or MobileComputer or Other;
}
