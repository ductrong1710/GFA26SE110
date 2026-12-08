using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FarmMonitoring.Infrastructure.Persistence.Configurations;
public sealed class DeviceIncidentConfiguration : IEntityTypeConfiguration<DeviceIncident>
{
    public void Configure(EntityTypeBuilder<DeviceIncident> b)
    {
        b.ToTable("device_incidents", t => t.HasCheckConstraint("ck_device_incidents_equipment_source",
            "(electronic_rental_id IS NULL AND installation_setup_id IS NULL AND installed_zone_id IS NULL) OR " +
            "(electronic_rental_id IS NOT NULL AND installation_setup_id IS NOT NULL AND rental_device_assignment_id IS NULL)"));
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id").UseIdentityByDefaultColumn();
        b.Property(x => x.FarmId).HasColumnName("farm_id");
        b.Property(x => x.RentalDeviceAssignmentId).HasColumnName("rental_device_assignment_id");
        b.Property(x => x.ElectronicRentalId).HasColumnName("electronic_rental_id");
        b.Property(x => x.InstallationSetupId).HasColumnName("installation_setup_id");
        b.Property(x => x.InstalledZoneId).HasColumnName("installed_zone_id");
        b.Property(x => x.DeviceCode).HasColumnName("device_code").HasMaxLength(150).IsRequired();
        b.Property(x => x.ReporterId).HasColumnName("reporter_id");
        b.Property(x => x.Description).HasColumnName("description").HasMaxLength(4000).IsRequired();
        b.Property(x => x.ReportedZoneId).HasColumnName("reported_zone_id");
        b.Property(x => x.DetectedAt).HasColumnName("detected_at");
        b.Property(x => x.SymptomCode).HasColumnName("symptom_code").HasMaxLength(32);
        b.Property(x => x.ReportedImpact).HasColumnName("reported_impact").HasMaxLength(1000);
        b.Property(x => x.ClientRequestId).HasColumnName("client_request_id").HasMaxLength(100);
        b.Property(x => x.PayloadHash).HasColumnName("payload_hash").HasMaxLength(64);
        b.Property(x => x.ReportedAt).HasColumnName("reported_at");
        b.Property(x => x.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(30).IsRequired();
        b.Property(x => x.MissionId).HasColumnName("mission_id");
        b.HasOne<Farm>().WithMany().HasForeignKey(x => x.FarmId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.RentalDeviceAssignment).WithMany().HasForeignKey(x => x.RentalDeviceAssignmentId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.ElectronicRental).WithMany().HasForeignKey(x => x.ElectronicRentalId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.InstallationSetup).WithMany().HasForeignKey(x => x.InstallationSetupId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.InstalledZone).WithMany().HasForeignKey(x => x.InstalledZoneId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Zone>().WithMany().HasForeignKey(x => x.ReportedZoneId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.ReporterId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Mission>().WithMany().HasForeignKey(x => x.MissionId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.FarmId, x.Id });
        b.HasIndex(x => x.ReporterId);
        b.HasIndex(x => new { x.ReporterId, x.ClientRequestId }).IsUnique().HasFilter("client_request_id IS NOT NULL");
    }
}
