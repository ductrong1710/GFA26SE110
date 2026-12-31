using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using FarmMonitoring.Application.Features.Farms;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;

namespace FarmMonitoring.Infrastructure.Persistence;

internal static class FarmAccessQuery
{
    public static IQueryable<Mission> VisibleMissions(AppDbContext db, FarmAccessScope scope)
    {
        var missions = db.Missions.AsNoTracking();
        if (scope.IsAdministrator) return missions;
        var farms = AssignedFarmIds(db, scope.UserId);
        return missions.Where(x => x.CreatedByUserId == scope.UserId && farms.Contains(x.FarmId));
    }

    public static IQueryable<RentalDeviceAssignment> RentalAssignments(AppDbContext db, FarmAccessScope scope)
    {
        var farms = AssignedFarmIds(db, scope.UserId);
        return db.RentalDeviceAssignments.Where(x => x.ReturnedAt == null && x.Contract.Status != RentalStatus.ENDED &&
            (scope.IsAdministrator || x.Contract.OwnerId == scope.UserId && farms.Contains(x.Contract.FarmId)));
    }

    public static IQueryable<int> AssignedFarmIds(AppDbContext db, int userId) => db.UserFarms.Where(x =>
        x.UserId == userId && x.User.IsActive && x.User.UserRoles.Any(r =>
            r.Role.Name == RoleNames.FarmOwner)).Select(x => x.FarmId);

    // Legacy farms without an electronic rental keep the existing active-farm rule.
    public static IQueryable<int> AwaitingActivation(AppDbContext db, int ownerId, DateTimeOffset now)
    {
        var active = ActiveElectronicRentals(db, new FarmAccessScope(ownerId, false), now);
        return db.Set<ElectronicRental>().Where(r => r.Request != null && r.Request.OwnerId == ownerId &&
            r.ActivatedAt == null && r.CancellationJson == null &&
            !active.Any(a => a.Request!.FarmId == r.Request.FarmId)).Select(r => r.Request!.FarmId);
    }

    public static IQueryable<ElectronicRental> ActiveElectronicRentals(AppDbContext db, FarmAccessScope scope, DateTimeOffset now)
    {
        var farms = AssignedFarmIds(db, scope.UserId);
        return db.Set<ElectronicRental>().Where(x => x.ActivatedAt != null &&
            x.RentalContract != null && x.RentalContract.Status == RentalStatus.ACTIVE &&
            x.RentalContract.StartAt <= now && now < x.RentalContract.EndAt && x.Request!.Farm.IsActive &&
            (scope.IsAdministrator || x.RentalContract.OwnerId == scope.UserId && farms.Contains(x.RentalContract.FarmId)));
    }

    public static IQueryable<InstallationDeviceSetup> Mf01ClaimedSetups(AppDbContext db) =>
        db.Set<InstallationDeviceSetup>().Where(s =>
            s.ServicePlanId != null || db.Set<ElectronicRentalFarmSerial>().Any(x => x.SetupId == s.Id) ||
            db.Set<RentalInstalledSerial>().Any(x => x.SetupId == s.Id) ||
            s.StockSerial.ReleasedAt == null &&
                (s.StockSerial.Report.Job.InstallationRequest.RentalSupplementId != null ||
                 db.Set<ElectronicRental>().Any(r => r.ProposalId == s.StockSerial.Report.Job.InstallationRequest.ProposalId) ||
                 db.Set<RentalZoneExpansion>().Any(e => e.ProposalId == s.StockSerial.Report.Job.InstallationRequest.ProposalId)));

    public static IQueryable<RentalInstalledSerial> ElectronicEquipment(AppDbContext db, FarmAccessScope scope, DateTimeOffset now)
    {
        var farms = AssignedFarmIds(db, scope.UserId);
        return db.Set<ElectronicRentalZone>().Where(x => x.StartsAt <= now && x.EndsAt > now &&
                x.Rental.RentalContract!.Status == RentalStatus.ACTIVE &&
                (scope.IsAdministrator || x.Rental.RentalContract.OwnerId == scope.UserId &&
                    farms.Contains(x.Rental.RentalContract.FarmId)))
            .SelectMany(x => x.Serials).Where(x => x.Setup.ReleasedAt == null);
    }

    // UAVs and UAV gateways have a direct MF01 Farm association. Old MF01 rows are also read
    // through their former Zone association for backward compatibility, but only the main
    // contract controls their entitlement and listing.
    public static IQueryable<ElectronicRentalFarmSerial> ElectronicFarmSerials(AppDbContext db, FarmAccessScope scope, DateTimeOffset now)
    {
        var active = ActiveElectronicRentals(db, scope, now);
        return db.Set<ElectronicRentalFarmSerial>().Where(x => active.Any(r => r.Id == x.ElectronicRentalId))
            .Where(x => x.Setup.ReleasedAt == null && x.Setup.FunctionalCheck &&
                x.Setup.StockSerial.ReleasedAt == null && x.Setup.StockSerial.Device.Status == InventoryDeviceStatus.Issued &&
                (x.Setup.UavId != null || x.Setup.GatewayId != null && db.Gateways.Any(g =>
                    g.Id == x.Setup.GatewayId && g.GatewayType == "UAV_GATEWAY")));
    }

    public static IQueryable<RentalInstalledSerial> ElectronicFarmLegacySerials(AppDbContext db, FarmAccessScope scope, DateTimeOffset now)
    {
        var active = ActiveElectronicRentals(db, scope, now);
        var activeTerms = db.Set<ElectronicRentalZone>().Where(x => active.Any(r => r.Id == x.ElectronicRentalId));
        return from term in activeTerms
               from serial in term.Serials
               where serial.Setup.ReleasedAt == null && serial.Setup.FunctionalCheck &&
                   serial.Setup.StockSerial.ReleasedAt == null && serial.Setup.StockSerial.Device.Status == InventoryDeviceStatus.Issued &&
                   (serial.Setup.UavId != null || serial.Setup.GatewayId != null && db.Gateways.Any(g =>
                       g.Id == serial.Setup.GatewayId && g.GatewayType == "UAV_GATEWAY"))
               select serial;
    }

    public static IQueryable<int> PendingExpansionZoneIds(AppDbContext db) => db.Set<RentalZoneExpansion>()
        .Where(x => x.ZoneId != null && x.ActivatedAt == null).Select(x => x.ZoneId!.Value);

    public static IQueryable<int> ExpiredElectronicZoneIds(AppDbContext db, DateTimeOffset now) =>
        db.Set<ElectronicRentalZone>().Where(x => x.EndsAt <= now
            || x.Rental.RentalContract!.Status == RentalStatus.ENDED).Select(x => x.ZoneId);

    // Compose an expression tree so membership restriction is translated into SQL before pagination/aggregation.
    public static IQueryable<T> ForFarms<T>(this IQueryable<T> rows, AppDbContext db, FarmAccessScope scope, Expression<Func<T, int?>> farm)
    {
        if (scope.IsAdministrator) return rows;
        var ids = AssignedFarmIds(db, scope.UserId);
        var present = Expression.Property(farm.Body, nameof(Nullable<int>.HasValue));
        var value = Expression.Property(farm.Body, nameof(Nullable<int>.Value));
        var contains = Expression.Call(typeof(Queryable), nameof(Queryable.Contains), [typeof(int)], ids.Expression, value);
        return rows.Where(Expression.Lambda<Func<T, bool>>(Expression.AndAlso(present, contains), farm.Parameters));
    }

    public static IQueryable<Alert> OperationalAlerts(AppDbContext db)
    {
        var pending = PendingExpansionZoneIds(db);
        return db.Alerts.Where(x => x.HistoricalZoneId != null
            ? !pending.Contains(x.HistoricalZoneId.Value)
            : (x.SensorNode == null || !pending.Contains(x.SensorNode.ZoneId)) &&
              (x.SensorChannel == null || !pending.Contains(x.SensorChannel.SensorNode.ZoneId)));
    }

    public static IQueryable<Alert> VisibleAlerts(AppDbContext db, FarmAccessScope scope)
    {
        var rows = OperationalAlerts(db);
        if (scope.IsAdministrator) return rows;
        var farms = AssignedFarmIds(db, scope.UserId);
        return rows.Where(x => x.SensorChannel != null || x.SensorNode != null
            ? x.HistoricalOwnerId == scope.UserId && x.HistoricalFarmId != null && farms.Contains(x.HistoricalFarmId.Value) ||
                x.HistoricalOwnerId == null &&
                farms.Contains(x.SensorChannel != null ? x.SensorChannel.SensorNode.Zone.FarmId : x.SensorNode!.Zone.FarmId)
            : x.Mission != null && farms.Contains(x.Mission.FarmId));
    }
}
