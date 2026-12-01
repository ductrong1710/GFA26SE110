using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.PublicInformation;
using FarmMonitoring.Domain.Entities;

namespace FarmMonitoring.UnitTests;

public sealed class PublicCatalogValidationTests
{
    [Fact]
    public async Task DeviceCatalogRequiresPositiveWholeVndForRental()
    {
        var service = CreateService();
        var request = Device(rent: 0m, allowRental: true);

        await Assert.ThrowsAsync<FluentValidation.ValidationException>(() => service.SaveAsync(null, request, CancellationToken.None));
    }

    [Fact]
    public async Task DeviceCatalogRejectsMeasurementsOutsideSupportedHardwareScope()
    {
        var service = CreateService();
        var request = Device(measurements: "[\"light_intensity\"]");

        await Assert.ThrowsAsync<FluentValidation.ValidationException>(() => service.SaveAsync(null, request, CancellationToken.None));
    }

    [Fact]
    public async Task Dht11MayMapToBothSupportedAirMeasurements()
    {
        var service = CreateService();
        var request = Device(measurements: "[\"air_temperature\",\"air_humidity\"]");

        var result = await service.SaveAsync(null, request, CancellationToken.None);

        Assert.Equal("SENSOR-DHT11", result.Sku);
        Assert.Equal("DHT11", result.Model);
    }

    private static PublicContentService CreateService() => new(new Repository(), new PageQueryValidator());

    private static PublicContentRequest Device(decimal? rent = 15000m, bool allowRental = true,
        string measurements = "[\"air_temperature\"]") => new(0, "DEVICE", "Cảm biến", "Mô tả", rent,
            null, false, null, "SENSOR-DHT11", "DHT11", measurements, null, allowRental, true);

    private sealed class Repository : IPublicContentRepository
    {
        public Task<PublicEntry?> PublishedDeviceAsync(int id, CancellationToken ct) => throw new NotSupportedException();
        public Task<PagedResult<ManagedEntry>> ManagedAsync(PageQuery page, PublicContentKind? kind, CancellationToken ct) => throw new NotImplementedException();
        public Task<IReadOnlyList<ManagedEntry>> ManagedContactsAsync(CancellationToken ct) => throw new NotImplementedException();
        public Task<PublicContentKind?> KindAsync(int id, CancellationToken ct) => throw new NotImplementedException();
        public Task<ManagedEntry> SaveAsync(int? id, PublicContentRequest request, PublicContentKind kind, EvidenceImage? image, CancellationToken ct) =>
            Task.FromResult(new ManagedEntry(1, kind.ToString(), request.Title, request.Body, request.EstimatedMonthlyRentVnd,
                false, false, 1, null, request.Sku, request.Model, request.MeasurementsJson, request.TechnicalSpecifications, request.AllowRental, request.Available));
        public Task<ManagedEntry> PublishAsync(int id, int revision, bool publish, CancellationToken ct, bool confirmSpecifications = false) => throw new NotImplementedException();
        public Task<PagedResult<PublicEntry>> PublishedAsync(PageQuery page, CancellationToken ct) => throw new NotImplementedException();
        public Task<PagedResult<PublicEntry>> PublishedAsync(PageQuery page, PublicContentKind kind, CancellationToken ct) => throw new NotImplementedException();
        public Task<IReadOnlyList<PublicEntry>> PublishedAsync(PublicContentKind kind, CancellationToken ct) => throw new NotImplementedException();
        public Task<PublicImage?> PublishedImageAsync(int id, CancellationToken ct) => throw new NotImplementedException();
    }
}
