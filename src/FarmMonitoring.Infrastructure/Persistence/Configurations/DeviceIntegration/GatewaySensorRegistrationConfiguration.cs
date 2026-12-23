using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FarmMonitoring.Infrastructure.Persistence.Configurations;

public sealed class GatewaySensorRegistrationConfiguration : IEntityTypeConfiguration<GatewaySensorRegistration>
{
    public void Configure(EntityTypeBuilder<GatewaySensorRegistration> b)
    {
        b.ToTable("gateway_sensor_registrations", t =>
            t.HasCheckConstraint("ck_gateway_sensor_registration_distinct_gateways", "\"UavGatewayId\" <> \"SensorGatewayId\""));
        b.HasKey(x => x.Id);
        b.Property(x => x.EspLastSeenAt).HasColumnType("timestamp with time zone");
        b.Property(x => x.EspChipId).HasMaxLength(6);
        b.Property(x => x.EspFirmwareVersion).HasMaxLength(32);
        b.Property(x => x.RegisteredAt).HasColumnType("timestamp with time zone");
        b.Property(x => x.RevokedAt).HasColumnType("timestamp with time zone");
        b.HasOne(x => x.UavGateway).WithMany().HasForeignKey(x => x.UavGatewayId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.SensorGateway).WithMany().HasForeignKey(x => x.SensorGatewayId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.SensorNode).WithMany().HasForeignKey(x => x.SensorNodeId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.RegisteredByUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.RevokedByUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.SensorGatewayId).HasFilter("\"RevokedAt\" IS NULL").IsUnique();
        b.HasIndex(x => x.SensorNodeId).HasFilter("\"RevokedAt\" IS NULL").IsUnique();
        b.HasIndex(x => new { x.UavGatewayId, x.RevokedAt, x.Id });
        b.HasIndex(x => new { x.SensorGatewayId, x.RevokedAt });
        b.HasIndex(x => new { x.SensorNodeId, x.RevokedAt });
    }
}
