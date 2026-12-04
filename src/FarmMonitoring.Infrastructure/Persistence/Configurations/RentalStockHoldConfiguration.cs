using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FarmMonitoring.Infrastructure.Persistence.Configurations;

internal sealed class RentalStockHoldConfiguration : IEntityTypeConfiguration<RentalStockHold>,
    IEntityTypeConfiguration<RentalStockHoldLine>
{
    public void Configure(EntityTypeBuilder<RentalStockHold> builder)
    {
        builder.ToTable("rental_stock_holds", table =>
        {
            table.HasCheckConstraint("ck_rental_stock_hold_status", "status IN ('Temporary', 'Confirmed', 'Released')");
            table.HasCheckConstraint("ck_rental_stock_hold_source", "num_nonnulls(device_proposal_id, rental_supplement_id, crop_conversion_id) = 1");
        });
        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.DeviceProposalId).HasColumnName("device_proposal_id");
        builder.Property(x => x.RentalSupplementId).HasColumnName("rental_supplement_id");
        builder.Property(x => x.CropConversionId).HasColumnName("crop_conversion_id");
        builder.HasOne<CropConversion>().WithMany().HasForeignKey(x => x.CropConversionId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => x.CropConversionId).IsUnique().HasFilter("status IN ('Temporary', 'Confirmed')");
        builder.HasOne<RentalSupplement>().WithMany().HasForeignKey(x => x.RentalSupplementId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => x.RentalSupplementId).IsUnique().HasFilter("status IN ('Temporary', 'Confirmed')");
        builder.Property(x => x.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.CreatedAt).HasColumnName("created_at");
        builder.Property(x => x.ExpiresAt).HasColumnName("expires_at");
        builder.Property(x => x.ConfirmedAt).HasColumnName("confirmed_at");
        builder.Property(x => x.ReleasedAt).HasColumnName("released_at");
        builder.Property(x => x.ReleaseReason).HasColumnName("release_reason").HasMaxLength(1000);
        builder.HasOne(x => x.Proposal).WithMany().HasForeignKey(x => x.DeviceProposalId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => x.DeviceProposalId).IsUnique().HasFilter("status IN ('Temporary', 'Confirmed')");
    }

    public void Configure(EntityTypeBuilder<RentalStockHoldLine> builder)
    {
        builder.ToTable("rental_stock_hold_lines", table => table.HasCheckConstraint("ck_rental_stock_hold_quantity", "quantity > 0"));
        builder.HasKey(x => new { x.HoldId, x.InventoryDeviceTypeId });
        builder.Property(x => x.HoldId).HasColumnName("hold_id");
        builder.Property(x => x.InventoryDeviceTypeId).HasColumnName("inventory_device_type_id");
        builder.Property(x => x.Sku).HasColumnName("sku").HasMaxLength(64);
        builder.Property(x => x.Quantity).HasColumnName("quantity");
        builder.HasOne(x => x.Hold).WithMany(x => x.Lines).HasForeignKey(x => x.HoldId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<InventoryDeviceType>().WithMany().HasForeignKey(x => x.InventoryDeviceTypeId).OnDelete(DeleteBehavior.Restrict);
    }
}
