using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FarmMonitoring.Infrastructure.Persistence.Configurations;

public sealed class InstallationTripConfiguration : IEntityTypeConfiguration<InstallationTrip>
{
    public void Configure(EntityTypeBuilder<InstallationTrip> b)
    {
        b.ToTable("installation_trips", t => t.HasCheckConstraint("ck_installation_trip_source",
            "num_nonnulls(\"JobId\", \"RentalRetrievalId\") = 1"));
        b.HasIndex(x => new { x.JobId, x.Number }).IsUnique();
        b.HasIndex(x => x.JobId).IsUnique().HasFilter("\"ReturnedAt\" IS NULL");
        b.HasIndex(x => x.TechnicianId).IsUnique().HasFilter("\"DepartedAt\" IS NOT NULL AND \"ReturnedAt\" IS NULL");
        b.HasOne(x => x.Job).WithMany().HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<RentalZoneRetrieval>().WithMany().HasForeignKey(x => x.RentalRetrievalId)
            .OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.RentalRetrievalId, x.Number }).IsUnique();
        b.HasIndex(x => x.SupplementSourceReportId).IsUnique();
        b.HasOne<InstallationReport>().WithMany().HasForeignKey(x => x.SupplementSourceReportId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.TechnicianId).OnDelete(DeleteBehavior.Restrict);
        b.Property(x => x.PlanJson).HasColumnType("jsonb");
        b.Property(x => x.ArrivalImagesJson).HasColumnType("jsonb");
        b.Property(x => x.ReportDraftJson).HasColumnType("jsonb");
    }
}

public sealed class InstallationDeviceSetupConfiguration : IEntityTypeConfiguration<InstallationDeviceSetup>
{
    public void Configure(EntityTypeBuilder<InstallationDeviceSetup> b)
    {
        b.ToTable("installation_device_setups", t =>
        {
            t.HasCheckConstraint("ck_installation_setup_identity",
                "num_nonnulls(\"SensorNodeId\", \"GatewayId\", \"UavId\") = 1 OR " +
                "(\"EquipmentScope\" = 'ZONE' AND NOT \"FunctionalCheck\" AND num_nonnulls(\"SensorNodeId\", \"GatewayId\", \"UavId\") = 0)");
            t.HasCheckConstraint("ck_installation_setup_equipment_scope",
                "(\"EquipmentScope\" = 'ZONE' AND \"ZoneId\" IS NOT NULL AND \"FarmId\" IS NULL) OR " +
                "(\"EquipmentScope\" = 'FARM' AND \"ZoneId\" IS NULL AND \"FarmId\" IS NOT NULL AND \"SensorNodeId\" IS NULL)");
            t.HasCheckConstraint("ck_installation_setup_coordinates",
                "num_nonnulls(\"Latitude\", \"Longitude\") = 2 OR " +
                "(\"EquipmentScope\" = 'FARM' AND num_nonnulls(\"GatewayId\", \"UavId\") = 1 AND " +
                "num_nonnulls(\"Latitude\", \"Longitude\", \"RawGpsLatitude\", \"RawGpsLongitude\") = 0)");
        });
        b.ToTable(t => t.HasCheckConstraint("ck_setup_work_source", """num_nonnulls("TripId","ServicePlanId") = 1"""));
        b.HasOne(x => x.ServicePlan).WithMany().HasForeignKey(x => x.ServicePlanId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.ServicePlanId).IsUnique();
        b.Property(x => x.EquipmentScope).HasMaxLength(4).HasDefaultValue("ZONE");
        b.HasOne<Farm>().WithMany().HasForeignKey(x => x.FarmId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.StockSerialId).IsUnique().HasFilter("\"ReleasedAt\" IS NULL");
        b.HasIndex(x => x.GatewayId).IsUnique().HasFilter("\"ReleasedAt\" IS NULL AND \"GatewayId\" IS NOT NULL");
        b.HasIndex(x => x.UavId).IsUnique().HasFilter("\"ReleasedAt\" IS NULL AND \"UavId\" IS NOT NULL");
        b.HasOne(x => x.StockSerial).WithMany().HasForeignKey(x => x.StockSerialId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<InstallationTrip>().WithMany().HasForeignKey(x => x.TripId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Zone>().WithMany().HasForeignKey(x => x.ZoneId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<SensorNode>().WithMany().HasForeignKey(x => x.SensorNodeId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Gateway>().WithMany().HasForeignKey(x => x.GatewayId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Uav>().WithMany().HasForeignKey(x => x.UavId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.ConfirmedByUserId).OnDelete(DeleteBehavior.Restrict);
        b.Property(x => x.Latitude).HasPrecision(10, 7);
        b.Property(x => x.Longitude).HasPrecision(10, 7);
        b.Property(x => x.RawGpsLatitude).HasPrecision(10, 7);
        b.Property(x => x.RawGpsLongitude).HasPrecision(10, 7);
        b.Property(x => x.PositionAdjustmentReason).HasMaxLength(1000);
        b.Property(x => x.Notes).HasMaxLength(2000);
    }
}

public sealed class InstallationGatewayConfigurationMapping : IEntityTypeConfiguration<InstallationGatewayConfiguration>
{
    public void Configure(EntityTypeBuilder<InstallationGatewayConfiguration> b)
    {
        b.ToTable("installation_gateway_configurations", t => t.HasCheckConstraint("ck_gateway_config_work_source", """num_nonnulls("JobId","ServicePlanId") = 1"""));
        b.HasOne(x => x.ServicePlan).WithMany().HasForeignKey(x => x.ServicePlanId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.ServicePlanId, x.SensorGatewaySetupId, x.Version }).IsUnique();
        b.HasIndex(x => new { x.JobId, x.SensorGatewaySetupId, x.Version }).IsUnique();
        b.HasIndex(x => new { x.JobId, x.RegistrationId }).IsUnique().HasFilter("\"SupersededAt\" IS NULL");
        b.HasOne(x => x.Job).WithMany().HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Registration).WithMany().HasForeignKey(x => x.RegistrationId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.SensorGatewaySetup).WithMany().HasForeignKey(x => x.SensorGatewaySetupId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.UavGatewaySetup).WithMany().HasForeignKey(x => x.UavGatewaySetupId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.SavedByUserId).OnDelete(DeleteBehavior.Restrict);
        b.Property(x => x.PayloadJson).HasColumnType("jsonb");
        b.Property(x => x.PayloadHash).HasMaxLength(64);
    }
}

public sealed class InstallationChannelBindingConfiguration : IEntityTypeConfiguration<InstallationChannelBinding>
{
    public void Configure(EntityTypeBuilder<InstallationChannelBinding> b)
    {
        b.ToTable("installation_channel_bindings");
        b.HasOne<InstallationDeviceSetup>().WithMany(x => x.Channels).HasForeignKey(x => x.SetupId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<SensorChannel>().WithMany().HasForeignKey(x => x.SensorChannelId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.SensorChannelId).IsUnique().HasFilter("\"ReleasedAt\" IS NULL");
    }
}

public sealed class InstallationDeviceFaultConfiguration : IEntityTypeConfiguration<InstallationDeviceFault>
{
    public void Configure(EntityTypeBuilder<InstallationDeviceFault> b)
    {
        b.ToTable("installation_device_faults", t => t.HasCheckConstraint("ck_installation_device_fault_source",
            """num_nonnulls("ProposalLineId","RentalSupplementLineId","CropConversionLineNo") = 1 AND ("CropConversionLineNo" IS NULL OR "CropConversionLineNo" > 0)"""));
        b.Ignore(x => x.LineKey);
        b.HasOne<RentalSupplementLine>().WithMany().HasForeignKey(x => x.RentalSupplementLineId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.StockSerialId).IsUnique();
        b.HasOne<InstallationStockSerial>().WithMany().HasForeignKey(x => x.StockSerialId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<InstallationStockSerial>().WithMany().HasForeignKey(x => x.ReplacementStockSerialId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<InstallationTrip>().WithMany().HasForeignKey(x => x.TripId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ProposalLine>().WithMany().HasForeignKey(x => x.ProposalLineId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.ReportedByUserId).OnDelete(DeleteBehavior.Restrict);
        b.Property(x => x.Reason).HasMaxLength(2000);
        b.Property(x => x.ImagesJson).HasColumnType("jsonb");
    }
}
