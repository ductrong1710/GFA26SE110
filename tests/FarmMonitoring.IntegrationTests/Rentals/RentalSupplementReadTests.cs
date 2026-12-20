using FarmMonitoring.Application.Common;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using FarmMonitoring.Infrastructure.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

public sealed class RentalSupplementReadTests
{
    [Fact]
    public async Task List_and_contract_batch_shared_catalog_and_zone_data_within_the_current_scope()
    {
        await using var factory = new ApiFactory { SeedAccountDomain = "example.test" };
        await factory.InitializeAsync();
        var farm = await new RentalEntitlementTests(factory).SeedMf01FarmGraphAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var commands = 0;
        var options = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(factory.ConnectionString)
            .LogTo(_ => commands++, [RelationalEventId.CommandExecuted]).Options;
        await using var db = new AppDbContext(options);
        var repository = ActivatorUtilities.CreateInstance<RentalSupplementRepository>(scope.ServiceProvider, db);
        var zones = await db.Set<ElectronicRentalZone>().Where(x => x.ElectronicRentalId == farm.ElectronicRentalId)
            .ToDictionaryAsync(x => x.ZoneId);
        var zoneA = zones[farm.ZoneAId];
        var zoneB = zones[farm.ZoneBId];
        var survey = await db.Set<SurveyZone>().Include(x => x.Survey).SingleAsync(x => x.Id == zoneA.SurveyZoneId);
        survey.Crop = "Rice";
        var now = DateTimeOffset.UtcNow;
        db.Add(new CropConversion
        {
            ZoneId = zoneB.ZoneId, RentalZoneId = zoneB.Id, OwnerId = farm.OwnerId, ConsultationId = survey.Survey.ConsultationId,
            RequestedCrop = "Corn", Status = CropConversionStatus.Completed, CreatedAt = now
        });
        var product = new PublicContent
        {
            Kind = PublicContentKind.DEVICE, Title = "Fixture sensor", Published = false, EstimatedMonthlyRentVnd = 5000,
            InventoryDeviceTypeId = await db.Set<InventoryDevice>().Where(x => x.Id == farm.ZoneAInventoryDeviceId)
                .Select(x => x.ProductId).SingleAsync()
        };
        var requests = Enumerable.Range(1, 5).Select(quantity => new RentalSupplement
        {
            RentalZoneId = quantity == 1 ? zoneA.Id : zoneB.Id, OwnerId = farm.OwnerId, CreatedAt = now,
            Status = quantity == 5 ? RentalSupplementStatus.Submitted : RentalSupplementStatus.Activated,
            Lines = [new RentalSupplementLine { Product = product, Quantity = quantity }]
        }).ToArray();
        db.AddRange(requests);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        commands = 0;
        var first = await repository.ListAsync(farm.OwnerId, new PageQuery { PageSize = 1 }, null, default);
        var singlePageCommands = commands;
        Assert.Equal(requests.Length, first.TotalItems);
        Assert.Equal(requests.Max(x => x.Id), Assert.Single(first.Items).Id);

        commands = 0;
        var page = await repository.ListAsync(farm.OwnerId, new PageQuery(), null, default);
        Assert.Equal(singlePageCommands, commands);
        Assert.Equal(requests.Select(x => x.Id).OrderDescending(), page.Items.Select(x => x.Id));
        foreach (var item in page.Items)
        {
            var expected = requests.Single(x => x.Id == item.Id);
            var line = Assert.Single(item.Lines);
            Assert.Equal(expected.Lines.Single().Quantity, line.Quantity);
            Assert.Equal(0, line.Available);
            Assert.Equal(5000m, line.MonthlyRentVnd);
            Assert.Equal(expected.RentalZoneId == zoneA.Id ? "Rice" : "Corn", item.Zone.Crop);
            Assert.Equal(expected.RentalZoneId == zoneA.Id ? (int?)null : requests[^1].Id, item.Zone.OpenRequestId);
        }

        commands = 0;
        var history = await repository.ContractAsync(farm.OwnerId, farm.ElectronicRentalId, default);
        Assert.InRange(commands, 1, singlePageCommands);
        Assert.Equal(requests[..^1].Select(x => x.Id).OrderDescending(), history.Select(x => x.Id));
        Assert.Empty(db.ChangeTracker.Entries());

        await db.UserFarms.Where(x => x.FarmId == farm.FarmId && x.UserId == farm.OwnerId).ExecuteDeleteAsync();
        Assert.Empty((await repository.ListAsync(farm.OwnerId, new PageQuery(), null, default)).Items);
        Assert.Empty(await repository.ContractAsync(farm.OwnerId, farm.ElectronicRentalId, default));
        Assert.Equal(history.Count, (await repository.ContractAsync(farm.AdminId, farm.ElectronicRentalId, default)).Count);
    }
}
