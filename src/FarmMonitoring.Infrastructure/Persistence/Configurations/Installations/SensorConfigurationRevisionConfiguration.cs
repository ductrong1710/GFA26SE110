using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FarmMonitoring.Infrastructure.Persistence.Configurations;

public sealed class SensorConfigurationRevisionConfiguration : IEntityTypeConfiguration<SensorConfigurationRevision>
{
    public void Configure(EntityTypeBuilder<SensorConfigurationRevision> b)
    {
        b.ToTable("sensor_configuration_revisions", t => t.HasCheckConstraint("ck_sensor_configuration_version", "version > 0"));
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityByDefaultColumn();
        b.Property(x => x.PayloadJson).HasColumnType("jsonb").IsRequired();
        b.Property(x => x.PayloadHash).HasMaxLength(64).IsRequired();
        b.HasIndex(x => new { x.JobId, x.SensorGatewaySetupId, x.Version }).IsUnique();
        b.HasOne<InstallationJob>().WithMany().HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<InstallationDeviceSetup>().WithMany().HasForeignKey(x => x.SensorGatewaySetupId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<SensorNode>().WithMany().HasForeignKey(x => x.SensorNodeId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.SavedByUserId).OnDelete(DeleteBehavior.Restrict);
        foreach (var property in b.Metadata.GetProperties())
            property.SetColumnName(System.Text.RegularExpressions.Regex.Replace(property.Name, "([a-z0-9])([A-Z])", "$1_$2").ToLowerInvariant());
    }
}
