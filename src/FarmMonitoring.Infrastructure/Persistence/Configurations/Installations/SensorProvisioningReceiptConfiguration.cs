using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FarmMonitoring.Infrastructure.Persistence.Configurations;

public sealed class SensorProvisioningReceiptConfiguration : IEntityTypeConfiguration<SensorProvisioningReceipt>
{
    public void Configure(EntityTypeBuilder<SensorProvisioningReceipt> b)
    {
        b.ToTable("sensor_provisioning_receipts", t => t.HasCheckConstraint("ck_provisioning_receipt_status",
            "version > 0 AND ((status = 'APPLIED' AND error_code = '') OR (status = 'ERROR' AND error_code <> ''))"));
        b.HasKey(x => x.Id); b.Property(x => x.Id).UseIdentityByDefaultColumn();
        b.Property(x => x.PayloadHash).HasMaxLength(64).IsRequired();
        b.Property(x => x.Status).HasMaxLength(16).IsRequired();
        b.Property(x => x.ErrorCode).HasMaxLength(64).IsRequired();
        b.HasIndex(x => new { x.ConfigurationId, x.GatewayId, x.Status, x.ErrorCode }).IsUnique();
        b.HasOne<SensorConfigurationRevision>().WithMany().HasForeignKey(x => x.ConfigurationId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Gateway>().WithMany().HasForeignKey(x => x.GatewayId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Gateway>().WithMany().HasForeignKey(x => x.SensorGatewayId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<SensorNode>().WithMany().HasForeignKey(x => x.SensorNodeId).OnDelete(DeleteBehavior.Restrict);
        foreach (var property in b.Metadata.GetProperties())
            property.SetColumnName(System.Text.RegularExpressions.Regex.Replace(property.Name, "([a-z0-9])([A-Z])", "$1_$2").ToLowerInvariant());
    }
}
