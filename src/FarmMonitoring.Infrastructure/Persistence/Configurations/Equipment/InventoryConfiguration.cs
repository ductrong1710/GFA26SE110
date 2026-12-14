using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FarmMonitoring.Infrastructure.Persistence.Configurations;

internal sealed class InventoryConfiguration : IEntityTypeConfiguration<InventoryDevice>,
    IEntityTypeConfiguration<StockImport>, IEntityTypeConfiguration<StockMovement>, IEntityTypeConfiguration<InventoryDeviceType>,
    IEntityTypeConfiguration<InventoryCategory>, IEntityTypeConfiguration<InventorySerialCounter>
{
    public void Configure(EntityTypeBuilder<InventoryCategory> builder)
    {
        builder.ToTable("inventory_categories");
        builder.Property(x => x.Id).HasColumnName("id").UseIdentityByDefaultColumn();
        builder.Property(x => x.Code).HasColumnName("code").HasMaxLength(64).IsRequired();
        builder.Property(x => x.Name).HasColumnName("name").HasMaxLength(200).IsRequired();
        builder.HasIndex(x => x.Code).IsUnique().HasDatabaseName("ux_inventory_category_code");
    }

    public void Configure(EntityTypeBuilder<InventoryDeviceType> builder)
    {
        builder.ToTable("inventory_device_types");
        builder.Property(x => x.Sku).HasMaxLength(64);
        builder.HasIndex(x => x.Sku).IsUnique().HasDatabaseName("ux_inventory_type_sku");
        builder.Property(x => x.Title).HasMaxLength(200);
        builder.Property(x => x.CategoryId).HasColumnName("category_id");
        builder.Property(x => x.Description).HasColumnName("description").HasMaxLength(2000);
        builder.HasOne(x => x.Category).WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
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
        // Shadow property keeps the existing entity JSON contract unchanged.
        builder.Property<string>("BatchKey").HasColumnName("batch_key").HasColumnType("text")
            .HasComputedColumnSql("NULLIF(UPPER(BTRIM(\"BatchCode\")), '')", stored: true);
        builder.HasIndex("ProductId", "BatchKey");
        builder.Property(x => x.Supplier).HasMaxLength(200);
        builder.Property(x => x.Note).HasMaxLength(1000);
        builder.Property(x => x.Status).HasConversion<string>().IsConcurrencyToken();
        builder.HasIndex(x => new { x.ProductId, x.Status });
        builder.HasOne<InventoryDeviceType>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<InventorySerialCounter> builder)
    {
        builder.ToTable("inventory_serial_counters", table =>
            table.HasCheckConstraint("ck_inventory_serial_sequence", "last_sequence >= 0"));
        builder.HasKey(x => new { x.ProductId, x.BatchKey });
        builder.Property(x => x.ProductId).HasColumnName("product_id");
        builder.Property(x => x.BatchKey).HasColumnName("batch_key").HasMaxLength(120);
        builder.Property(x => x.Prefix).HasColumnName("prefix").HasMaxLength(116).IsRequired();
        builder.Property(x => x.LastSequence).HasColumnName("last_sequence");
        builder.HasIndex(x => x.Prefix).IsUnique().HasDatabaseName("ux_inventory_serial_prefix");
        builder.HasOne<InventoryDeviceType>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<StockImport> builder)
    {
        builder.ToTable("stock_imports");
        builder.Property(x => x.SourceFile).HasMaxLength(255);
        builder.Property(x => x.Code).HasColumnName("code").HasMaxLength(64);
        builder.Property(x => x.WorkbookHash).HasColumnName("workbook_hash").HasMaxLength(64);
        builder.HasIndex(x => x.Code).IsUnique().HasDatabaseName("ux_stock_import_code");
        builder.HasIndex(x => x.ActorId);
        builder.HasIndex(x => x.WorkbookHash);
        builder.Property(x => x.RequestId).HasColumnName("request_id");
        builder.Property(x => x.RequestHash).HasColumnName("request_hash").HasMaxLength(64);
        builder.HasIndex(x => new { x.ActorId, x.RequestId }).IsUnique()
            .HasFilter("request_id IS NOT NULL").HasDatabaseName("ux_stock_import_actor_request");
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.ActorId).OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(x => x.Devices).WithOne().HasForeignKey(x => x.StockImportId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<StockMovement> builder)
    {
        builder.ToTable("stock_movements", t => t.HasCheckConstraint("ck_stock_movement_source",
            """num_nonnulls("InstallationStockReportId", service_material_serial_id) <= 1"""));
        builder.Property(x => x.ServiceMaterialSerialId).HasColumnName("service_material_serial_id");
        builder.HasOne<ServiceMaterialSerial>().WithMany()
            .HasForeignKey(nameof(StockMovement.ServiceMaterialSerialId), "DeviceId")
            .HasPrincipalKey(nameof(ServiceMaterialSerial.Id), nameof(ServiceMaterialSerial.InventoryDeviceId))
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => x.ServiceMaterialSerialId).IsUnique().HasDatabaseName("ux_service_material_issue_movement")
            .HasFilter("""service_material_serial_id IS NOT NULL AND "Status" = 'Issued'""");
        builder.Property(x => x.Status).HasConversion<string>();
        builder.Property(x => x.PreviousStatus).HasConversion<string>();
        builder.Property(x => x.Reason).HasMaxLength(1000);
        builder.HasOne(x => x.Device).WithMany().HasForeignKey("DeviceId").IsRequired().OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<InstallationStockReport>().WithMany().HasForeignKey(x => x.InstallationStockReportId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.ActorId).OnDelete(DeleteBehavior.Restrict);
    }
}
