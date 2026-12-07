using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FarmMonitoring.Infrastructure.Persistence.Configurations;

public sealed class RentalSupplementConfiguration :
    IEntityTypeConfiguration<RentalSupplement>, IEntityTypeConfiguration<RentalSupplementLine>,
    IEntityTypeConfiguration<RentalSupplementQuote>, IEntityTypeConfiguration<RentalSupplementFinalQuote>
{
    public void Configure(EntityTypeBuilder<RentalSupplement> b)
    {
        b.ToTable("rental_supplements");
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(32);
        b.Property(x => x.ReviewReason).HasMaxLength(1000);
        b.HasIndex(x => x.RentalZoneId).IsUnique().HasFilter("""
            "Status" NOT IN ('Rejected','Cancelled','Activated')
            """);
        b.HasOne(x => x.RentalZone).WithMany().HasForeignKey(x => x.RentalZoneId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.RequestId);
        b.HasMany(x => x.Quotes).WithOne().HasForeignKey(x => x.RequestId);
        b.HasMany(x => x.FinalQuotes).WithOne().HasForeignKey(x => x.RequestId);
        b.HasOne<InstallationAcceptance>().WithMany().HasForeignKey(x => x.AcceptanceId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<RentalSupplementLine> b)
    {
        b.ToTable("rental_supplement_lines", t => t.HasCheckConstraint("ck_rental_supplement_quantity", "\"Quantity\" > 0"));
        b.HasIndex(x => new { x.RequestId, x.ProductId }).IsUnique();
        b.HasOne(x => x.Product).WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<RentalSupplementQuote> b)
    {
        b.ToTable("rental_supplement_quotes");
        b.Property(x => x.SnapshotJson).HasColumnType("jsonb");
        b.Property(x => x.Sha256).HasMaxLength(64);
        b.HasIndex(x => new { x.RequestId, x.Version }).IsUnique();
        b.HasOne(x => x.Hold).WithMany().HasForeignKey(x => x.HoldId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.TermsVersion).WithMany().HasForeignKey(x => x.TermsVersionId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.AcceptedById).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.DeclinedById).OnDelete(DeleteBehavior.Restrict);
        b.Property(x => x.DeclineReason).HasMaxLength(1000);
    }

    public void Configure(EntityTypeBuilder<RentalSupplementFinalQuote> b)
    {
        b.ToTable("rental_supplement_final_quotes");
        b.Property(x => x.SnapshotJson).HasColumnType("jsonb");
        b.Property(x => x.Sha256).HasMaxLength(64);
        b.Property(x => x.PdfSha256).HasMaxLength(64);
        b.HasIndex(x => new { x.RequestId, x.Version }).IsUnique();
        b.HasOne<InstallationAcceptance>().WithMany().HasForeignKey(x => x.AcceptanceId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.AcceptedById).OnDelete(DeleteBehavior.Restrict);
    }
}
