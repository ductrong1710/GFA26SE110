using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FarmMonitoring.Infrastructure.Persistence.Configurations;

internal sealed class InstallationStockReportConfiguration : IEntityTypeConfiguration<InstallationStockReport>,
    IEntityTypeConfiguration<InstallationStockSerial>, IEntityTypeConfiguration<InstallationStockSpareQuantity>
{
    public void Configure(EntityTypeBuilder<InstallationStockSpareQuantity> b)
    {
        b.ToTable("installation_stock_spare_quantities", t =>
            t.HasCheckConstraint("ck_installation_stock_spare_quantity", "\"Quantity\" > 0"));
        b.HasKey(x => new { x.ReportId, x.TypeId });
        b.Property(x => x.Reason).HasMaxLength(1000);
        b.HasOne(x => x.Report).WithMany().HasForeignKey(x => x.ReportId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<InventoryDeviceType>().WithMany().HasForeignKey(x => x.TypeId).OnDelete(DeleteBehavior.Restrict);
    }
    public void Configure(EntityTypeBuilder<InstallationStockReport> b)
    {
        b.ToTable("installation_stock_reports");
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        b.HasOne<InstallationTrip>().WithMany().HasForeignKey(x => x.TripId).OnDelete(DeleteBehavior.Restrict);
        b.Property(x => x.EntriesJson).HasColumnType("jsonb");
        b.Property(x => x.Note).HasMaxLength(2000);
        b.Property(x => x.ReviewReason).HasMaxLength(1000);
        b.HasIndex(x => new { x.JobId, x.Version }).IsUnique();
        b.HasIndex(x => new { x.Status, x.SubmittedAt });
        b.HasOne(x => x.Job).WithMany().HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Hold).WithMany().HasForeignKey(x => x.HoldId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.TechnicianId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.ReviewedById).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<InstallationStockSerial> b)
    {
        b.ToTable("installation_stock_serials", t => t.HasCheckConstraint("ck_installation_stock_serial_source",
            """num_nonnulls("ProposalLineId","RentalSupplementLineId","CropConversionLineNo") <= 1 AND ("CropConversionLineNo" IS NULL OR "CropConversionLineNo" > 0)"""));
        b.ToTable(t => t.HasCheckConstraint("ck_stock_serial_issue_owner", """num_nonnulls("ReportId","ServiceMaterialSerialId") = 1"""));
        b.HasOne<ServiceMaterialSerial>().WithMany().HasForeignKey(x => x.ServiceMaterialSerialId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.ServiceMaterialSerialId).IsUnique();
        b.Ignore(x => x.LineKey);
        b.HasOne<RentalSupplementLine>().WithMany().HasForeignKey(x => x.RentalSupplementLineId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.InventoryDeviceId).IsUnique().HasFilter("\"ReleasedAt\" IS NULL");
        b.HasOne(x => x.Report).WithMany(x => x.Serials).HasForeignKey(x => x.ReportId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Device).WithMany().HasForeignKey(x => x.InventoryDeviceId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ProposalLine>().WithMany().HasForeignKey(x => x.ProposalLineId).OnDelete(DeleteBehavior.Restrict);
    }
}
