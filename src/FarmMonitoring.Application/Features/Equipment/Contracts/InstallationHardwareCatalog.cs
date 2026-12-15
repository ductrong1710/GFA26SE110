using FluentValidation;

namespace FarmMonitoring.Application.Features.Equipment;

public sealed record InstallationSensorDriver(string Code, string Label, string Signal, IReadOnlyList<string> Measurements);
public sealed record InstallationBoardPin(string Code, string Label, string Signal);
public sealed record InstallationSensorBoard(string Code, string Label, IReadOnlyList<InstallationBoardPin> Pins, string? BoardType = null);
public sealed record InstallationHardwareOptions(IReadOnlyList<InstallationSensorDriver> Drivers, IReadOnlyList<InstallationSensorBoard> Boards);

public static class InstallationHardwareCatalog
{
    public const string Analog = "ANALOG";
    public const string Digital = "DIGITAL";
    public const string NodeMcu = "NODEMCU_V2_ESP12E";
    public const string Dht11 = "DHT11";
    public const string SoilMoisture = "SOIL_MOISTURE";
    private const string LegacySoilMoisture = "SOIL_MOISTURE_ANALOG";

    public static InstallationHardwareOptions Options { get; } = new(
        Array.AsReadOnly(new InstallationSensorDriver[]
        {
            new(Dht11, "DHT11", Digital, Array.AsReadOnly(new[] { "air_temperature", "air_humidity" })),
            new(SoilMoisture, "Độ ẩm đất dạng điện trở", Analog, Array.AsReadOnly(new[] { "soil_moisture" })),
        }),
        Array.AsReadOnly(new InstallationSensorBoard[]
        {
            new(NodeMcu, "NodeMCU 1.0 / ESP-12E (profile nodemcuv2)", Array.AsReadOnly(new InstallationBoardPin[]
            {
                new("GPIO5", "D1 · GPIO5", Digital),
                new("GPIO4", "D2 · GPIO4", Digital),
                new("GPIO14", "D5 · GPIO14", Digital),
                new("GPIO12", "D6 · GPIO12", Digital),
                new("GPIO13", "D7 · GPIO13", Digital),
                new("A0", "A0 · Analog", Analog),
            }), "ESP8266"),
        }));

    public static string? CanonicalDriverCode(string? code) => code == LegacySoilMoisture ? SoilMoisture : code;

    public static InstallationSensorDriver? Driver(string? code) =>
        Options.Drivers.SingleOrDefault(x => x.Code == CanonicalDriverCode(code));
    public static InstallationSensorBoard? Board(string? code) => Options.Boards.SingleOrDefault(x => x.Code == code);

    public static string? DefaultBoard(string? role, string? boardCode) =>
        role == "SENSOR_GATEWAY" && string.IsNullOrWhiteSpace(boardCode) ? NodeMcu : boardCode;

    public static void ValidateSku(string? role, string? driverCode, string? boardCode)
    {
        if (role == "SENSOR" && Driver(driverCode) is null)
            throw new ValidationException("Chọn loại cảm biến hợp lệ cho SKU.");
        if (driverCode is not null && (role != "SENSOR" || Driver(driverCode) is null))
            throw new ValidationException("Driver chỉ hợp lệ với SKU cảm biến và phải có trong catalog.");
        if (boardCode is not null && (role != "SENSOR_GATEWAY" || Board(boardCode) is null))
            throw new ValidationException("Profile board chỉ hợp lệ với SKU Sensor Gateway và phải có trong catalog.");
    }

    public static void ValidateSignalPin(InstallationSensorDriver driver, InstallationSensorBoard? board,
        string? pin, ISet<string> occupied)
    {
        if (board?.Pins.Any(candidate => candidate.Code == pin && candidate.Signal == driver.Signal) != true || pin is null)
            throw new ValidationException("Chọn chân tương thích với driver và profile board của Sensor Gateway.");
        if (!occupied.Add(pin))
            throw new ValidationException("Hai cảm biến khác nhau không được dùng chung chân tín hiệu trên một Sensor Gateway.");
    }
}
