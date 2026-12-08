using System.Text.Json;
using System.Text.Json.Serialization;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Interfaces;
using FluentValidation;

namespace FarmMonitoring.Application.Features.TechnicalSupport;

public sealed record CreateDeviceIncidentRequest(int? RentalDeviceAssignmentId, string Description, int? MissionId = null, EvidenceImageData[]? Images = null,
    int? FarmId = null, int? RentalContractId = null, int? StockSerialId = null, int? ZoneId = null,
    int? ReportedZoneId = null, [property: JsonConverter(typeof(DetectedAtConverter))] DateTimeOffset? DetectedAt = null,
    string? SymptomCode = null, string? ReportedImpact = null);

// DateTimeOffset normally accepts timestamps without an offset using the server's local time zone.
internal sealed class DetectedAtConverter : JsonConverter<DateTimeOffset>
{
    public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String && reader.TryGetDateTimeOffset(out var timestamp))
        {
            var value = reader.GetString()!;
            if (value.EndsWith('Z') || value.Length >= 16 && value[^6] is '+' or '-' && value[^3] == ':')
                return timestamp.ToUniversalTime();
        }
        throw new JsonException("Thời điểm phát hiện phải có múi giờ Z hoặc ±HH:mm.");
    }

    public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value);
}
public sealed record ReportableContract(int Id, int FarmId, string FarmName, string Status, int? ElectronicRentalId);
public sealed record ReportableDevice(int Id, string Name, string? Sku, string Serial, string Status, int FarmId, string FarmName,
    int? ZoneId, string? ZoneName, string Kind, int? UavId, int? GatewayId, int? SensorNodeId, string? InstallationLocation);
public sealed record ReportableContractDevices(int FarmId, int? ElectronicRentalId, ReportableDevice[] Devices);
public sealed record IncidentInstalledDevice(int RentalContractId, int ElectronicRentalId, int StockSerialId, string Name, string? Sku,
    string Serial, string FarmName, int? ZoneId, string? ZoneName);
public sealed record DeviceIncidentSummary(int Id, int FarmId, int? RentalDeviceAssignmentId, string DeviceCode, string Description, DateTimeOffset ReportedAt, string Status, int? MissionId);
public sealed record DeviceIncidentDetail(int Id, int FarmId, int? RentalDeviceAssignmentId, string DeviceCode, string Description, DateTimeOffset ReportedAt, string Status, int? MissionId, int ReporterId, EvidenceImageData[] Images, int? ServiceJobId, IncidentInstalledDevice? InstalledDevice = null,
    int? ReportedZoneId = null, DateTimeOffset? DetectedAt = null, string? SymptomCode = null, string? ReportedImpact = null);
public sealed class CreateDeviceIncidentValidator : AbstractValidator<CreateDeviceIncidentRequest>
{
    public CreateDeviceIncidentValidator(TimeProvider clock)
    {
        RuleFor(x => x.RentalDeviceAssignmentId).GreaterThan(0).When(x => x.RentalDeviceAssignmentId.HasValue);
        RuleFor(x => x.FarmId).NotNull().When(x => x.RentalDeviceAssignmentId is null && x.StockSerialId is null);
        RuleFor(x => x.FarmId).GreaterThan(0);
        RuleFor(x => x.ZoneId).GreaterThan(0);
        RuleFor(x => x).Must(x => x.StockSerialId is null && x.RentalContractId is null && x.ZoneId is null ||
            x.StockSerialId > 0 && x.RentalContractId > 0 && x.RentalDeviceAssignmentId is null)
            .WithMessage("Hãy chọn đúng hợp đồng và thiết bị cần báo sự cố.");
        RuleFor(x => x.Description).NotEmpty().MaximumLength(4000);
        RuleFor(x => x.ReportedZoneId).GreaterThan(0).WithMessage("Mã Zone quan sát phải là số dương.");
        RuleFor(x => x.DetectedAt).Must(value => value is null || value <= clock.GetUtcNow())
            .WithMessage("Thời điểm phát hiện không được ở tương lai.");
        RuleFor(x => x.SymptomCode).Must(code => code is null or "DATA_LOSS" or "ABNORMAL_DATA" or "OPERATIONAL_ERROR" or "OTHER")
            .WithMessage("Mã triệu chứng không hợp lệ.");
        RuleFor(x => x.ReportedImpact).MaximumLength(1000).WithMessage("Mô tả tác động tối đa 1.000 ký tự.");
        RuleFor(x => x.MissionId).GreaterThan(0).When(x => x.MissionId.HasValue);
    }
}
public sealed class DeviceIncidentService(IDeviceIncidentRepository repository, ICurrentUser current, TimeProvider clock,
    IValidator<PageQuery> pages, IValidator<CreateDeviceIncidentRequest> creates)
{
    private int Actor => current.UserId ?? throw new AuthException("Authentication required.");
    public async Task<PagedResult<DeviceIncidentSummary>> ListAsync(PageQuery query, CancellationToken ct)
    {
        await pages.ValidateAndThrowAsync(query, ct);
        return await repository.ListAsync(Actor, query, ct);
    }
    public Task<DeviceIncidentDetail> GetAsync(int id, CancellationToken ct) => repository.GetAsync(id, Actor, ct);
    public async Task<PagedResult<ReportableContract>> ReportableContractsAsync(PageQuery query, CancellationToken ct)
    {
        await pages.ValidateAndThrowAsync(query, ct);
        return await repository.ReportableContractsAsync(Actor, query, clock.GetUtcNow(), ct);
    }
    public Task<ReportableContractDevices> ReportableDevicesAsync(int contractId, CancellationToken ct) =>
        repository.ReportableDevicesAsync(Actor, contractId, clock.GetUtcNow(), ct);
    public async Task<DeviceIncidentDetail> CreateAsync(CreateDeviceIncidentRequest request, CancellationToken ct)
    {
        await creates.ValidateAndThrowAsync(request, ct);
        var images = EvidenceImages.Decode(request.Images);
        var id = await repository.CreateAsync(Actor, request, images, clock.GetUtcNow(), ct);
        return await GetAsync(id, ct);
    }
}
