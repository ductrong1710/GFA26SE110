using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FarmMonitoring.Infrastructure.Persistence.Configurations;

public sealed class DriverCatalogConfiguration : IEntityTypeConfiguration<DriverManifestRelease>,
    IEntityTypeConfiguration<SensorDriverDefinition>, IEntityTypeConfiguration<GatewayDriverReport>, IEntityTypeConfiguration<DriverCatalogAudit>
{
    public void Configure(EntityTypeBuilder<DriverManifestRelease> b)
    {
        b.ToTable("driver_manifest_releases", t => t.HasCheckConstraint("ck_driver_release_publisher",
            "published_by_user_id IS NOT NULL OR (board_type = 'ESP8266' AND firmware_version = '1.3.0' " +
            $"AND source = '{OfficialDriverSeeder.Source}' AND manifest_hash = '{OfficialDriverSeeder.Hash}')"));
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).UseIdentityByDefaultColumn();
        b.Property(x => x.BoardType).HasMaxLength(64); b.Property(x => x.FirmwareVersion).HasMaxLength(32);
        b.Property(x => x.ManifestHash).HasMaxLength(64); b.Property(x => x.ManifestJson).HasColumnType("jsonb");
        b.Property(x => x.Source).HasMaxLength(256);
        b.HasIndex(x => new { x.BoardType, x.FirmwareVersion }).IsUnique();
        b.HasOne<User>().WithMany().HasForeignKey(x => x.PublishedByUserId).OnDelete(DeleteBehavior.Restrict);
        SnakeCase(b);
    }
    public void Configure(EntityTypeBuilder<SensorDriverDefinition> b)
    {
        b.ToTable("sensor_driver_definitions", t =>
        {
            t.HasCheckConstraint("ck_sensor_driver_status", "status IN ('ACTIVE','DEPRECATED')");
            t.HasCheckConstraint("ck_sensor_driver_revision", "revision > 0");
        });
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityByDefaultColumn();
        b.Property(x => x.DriverCode).HasMaxLength(64); b.Property(x => x.DriverVersion).HasMaxLength(32);
        b.Property(x => x.DisplayName).HasMaxLength(150); b.Property(x => x.InterfaceType).HasMaxLength(32);
        b.Property(x => x.Status).HasMaxLength(16); b.Property(x => x.Revision).IsConcurrencyToken();
        b.Property(x => x.DefinitionJson).HasColumnType("jsonb");
        b.HasIndex(x => new { x.ReleaseId, x.DriverCode }).IsUnique(); b.HasIndex(x => x.DriverCode);
        b.HasOne(x => x.Release).WithMany(x => x.Drivers).HasForeignKey(x => x.ReleaseId).OnDelete(DeleteBehavior.Restrict);
        SnakeCase(b);
    }
    public void Configure(EntityTypeBuilder<GatewayDriverReport> b)
    {
        b.ToTable("gateway_driver_reports"); b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityByDefaultColumn();
        b.Property(x => x.BoardType).HasMaxLength(64); b.Property(x => x.FirmwareVersion).HasMaxLength(32);
        b.Property(x => x.ManifestHash).HasMaxLength(64); b.Property(x => x.ManifestJson).HasColumnType("jsonb");
        b.HasIndex(x => new { x.GatewayId, x.SourceGatewayId, x.BoardType }).IsUnique();
        b.HasIndex(x => new { x.BoardType, x.FirmwareVersion, x.ManifestHash });
        b.HasOne<Gateway>().WithMany().HasForeignKey(x => x.GatewayId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Gateway>().WithMany().HasForeignKey(x => x.SourceGatewayId).OnDelete(DeleteBehavior.Restrict);
        SnakeCase(b);
    }
    public void Configure(EntityTypeBuilder<DriverCatalogAudit> b)
    {
        b.ToTable("driver_catalog_audits"); b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityByDefaultColumn();
        b.Property(x => x.Action).HasMaxLength(32); b.Property(x => x.BoardType).HasMaxLength(64);
        b.Property(x => x.FirmwareVersion).HasMaxLength(32); b.Property(x => x.DriverCode).HasMaxLength(64);
        b.Property(x => x.ManifestHash).HasMaxLength(64); b.Property(x => x.SnapshotJson).HasColumnType("jsonb");
        b.Property(x => x.Reason).HasMaxLength(500); b.HasIndex(x => x.At);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.ActorUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Gateway>().WithMany().HasForeignKey(x => x.GatewayId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Gateway>().WithMany().HasForeignKey(x => x.SourceGatewayId).OnDelete(DeleteBehavior.Restrict);
        SnakeCase(b);
    }
    private static void SnakeCase<T>(EntityTypeBuilder<T> builder) where T : class
    {
        // Local to these new tables; do not remap legacy entities.
        foreach (var property in builder.Metadata.GetProperties())
            property.SetColumnName(System.Text.RegularExpressions.Regex.Replace(property.Name, "([a-z0-9])([A-Z])", "$1_$2").ToLowerInvariant());
    }
}
