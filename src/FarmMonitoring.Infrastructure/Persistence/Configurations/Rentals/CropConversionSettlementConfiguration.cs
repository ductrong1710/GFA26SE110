using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FarmMonitoring.Infrastructure.Persistence.Configurations;

public sealed class CropConversionSettlementConfiguration : IEntityTypeConfiguration<CropConversionSettlement>
{
    public void Configure(EntityTypeBuilder<CropConversionSettlement> b)
    {
        b.ToTable("crop_conversion_settlements", table => table.HasCheckConstraint("ck_crop_settlement_version", """
            "Version" > 0 AND ("AcceptedAt" IS NULL) = ("AcceptedById" IS NULL)
            """));
        b.HasKey(x => x.Id);
        b.HasIndex(x => new { x.ConversionId, x.Version }).IsUnique();
        b.HasIndex(x => new { x.ConversionId, x.Sha256 }).IsUnique();
        b.Property(x => x.Sha256).HasMaxLength(64);
        b.Property(x => x.PdfSha256).HasMaxLength(64);
        b.HasOne<CropConversion>().WithMany().HasForeignKey(x => x.ConversionId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<CropConversionEstimate>().WithMany().HasForeignKey(x => x.EstimateId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<InstallationAcceptance>().WithMany().HasForeignKey(x => x.AcceptanceId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.PublishedById).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.AcceptedById).OnDelete(DeleteBehavior.Restrict);
    }
}
