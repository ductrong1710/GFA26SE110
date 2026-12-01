using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

[Collection("PostgreSQL Auth")]
public sealed class Mf03BaselineTests(ApiFactory factory)
{
    [Fact]
    public async Task Fixture_has_separate_owner_scopes_rental_and_cross_module_calendar_work()
    {
        var fixture = await Mf03Fixture.CreateAsync(factory);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.True(await db.UserFarms.AnyAsync(x => x.UserId == fixture.OwnerAId && x.FarmId == fixture.FarmAId));
        Assert.True(await db.UserFarms.AnyAsync(x => x.UserId == fixture.OwnerBId && x.FarmId == fixture.FarmBId));
        Assert.False(await db.UserFarms.AnyAsync(x => x.UserId == fixture.OwnerBId && x.FarmId == fixture.FarmAId));
        var assignment = await db.RentalDeviceAssignments.SingleAsync(x => x.Id == fixture.AssignmentId);
        Assert.Null(assignment.ReturnedAt);
        var rental = await db.RentalContracts.SingleAsync(x => x.Id == assignment.ContractId);
        Assert.Equal(fixture.OwnerAId, rental.OwnerId);
        Assert.Equal(RentalStatus.ACTIVE, rental.Status);
        var job = await db.InstallationJobs.SingleAsync(x => x.Id == fixture.InstallationJobId);
        Assert.Equal(fixture.TechnicianAId, job.TechnicianId);
        Assert.Equal(InstallationJobStatus.ASSIGNED, job.Status);
        Assert.Equal(fixture.Arrival.AddHours(2), job.ScheduledEndAt);
        Assert.NotEqual(fixture.TechnicianAId, fixture.TechnicianBId);
        Assert.Equal(2, await db.UserRoles.CountAsync(x =>
            (x.UserId == fixture.TechnicianAId || x.UserId == fixture.TechnicianBId) && x.Role.Name == "Technician"));
    }
}
