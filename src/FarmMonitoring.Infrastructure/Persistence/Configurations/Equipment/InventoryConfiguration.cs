using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FarmMonitoring.Infrastructure.Persistence.Configurations;

internal sealed class InventoryConfiguration : IEntityTypeConfiguration<InventoryDevice>,
    IEntityTypeConfiguration<StockImport>, IEntityTypeConfiguration<StockMovement>, IEntityTypeConfiguration<InventoryDeviceType>
{
    public void Configure(EntityTypeBuilder<InventoryDeviceType> builder)
    {
        builder.ToTable("inventory_device_types");
        builder.Property(x => x.Sku).HasMaxLength(64);
        builder.HasIndex(x => x.Sku).IsUnique().HasDatabaseName("ux_inventory_type_sku");
        builder.Property(x => x.Title).HasMaxLength(200);
        builder.Property(x => x.DeploymentRole).HasMaxLength(24);
        builder.Property(x => x.DriverCode).HasMaxLength(40);
        builder.Property(x => x.SensorBoardCode).HasMaxLength(40);
        builder.HasOne(x => x.FirmwareDriver).WithMany().HasForeignKey(x => x.FirmwareDriverId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.Property(x => x.MeasurementsJson).HasColumnType("jsonb");
        builder.Property(x => x.TechnicalSpecifications).HasMaxLength(2000);
        builder.Property(x => x.ImageType).HasMaxLength(20);
    }

    public void Configure(EntityTypeBuilder<InventoryDevice> builder)
    {
        builder.ToTable("inventory_devices");
        builder.Property(x => x.DeviceCode).HasMaxLength(120).IsRequired();
        builder.HasIndex(x => x.DeviceCode).IsUnique().HasDatabaseName("ux_inventory_device_code");
        builder.Property(x => x.PurchasePrice).HasPrecision(18, 0);
        builder.Property(x => x.BatchCode).HasMaxLength(120);
        builder.Property(x => x.Supplier).HasMaxLength(200);
        builder.Property(x => x.Note).HasMaxLength(1000);
        builder.Property(x => x.Status).HasConversion<string>().IsConcurrencyToken();
        builder.HasIndex(x => new { x.ProductId, x.Status });
        builder.HasOne<InventoryDeviceType>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<StockImport> builder)
    {
        builder.ToTable("stock_imports");
        builder.Property(x => x.SourceFile).HasMaxLength(255);
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.ActorId).OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(x => x.Devices).WithOne().HasForeignKey(x => x.StockImportId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<StockMovement> builder)
    {
        builder.ToTable("stock_movements");
        builder.Property(x => x.Status).HasConversion<string>();
        builder.Property(x => x.PreviousStatus).HasConversion<string>();
        builder.Property(x => x.Reason).HasMaxLength(1000);
        builder.HasOne(x => x.Device).WithMany().IsRequired().OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<InstallationStockReport>().WithMany().HasForeignKey(x => x.InstallationStockReportId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.ActorId).OnDelete(DeleteBehavior.Restrict);
    }
}
