using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FarmMonitoring.Infrastructure.Persistence.Configurations;

public sealed class CropConversionConfiguration : IEntityTypeConfiguration<CropConversion>
{
    public void Configure(EntityTypeBuilder<CropConversion> b)
    {
        b.ToTable("crop_conversions");
        b.HasIndex(x => x.ConsultationId).IsUnique();
        b.HasIndex(x => x.ZoneId).IsUnique().HasFilter(""" "Status" NOT IN ('Completed', 'Cancelled') """);
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
        b.Property(x => x.PreviousCrop).HasMaxLength(150);
        b.Property(x => x.RequestedCrop).HasMaxLength(150);
        b.Property(x => x.Notes).HasMaxLength(2000);
        b.Property(x => x.CancellationReason).HasMaxLength(2000);
        b.Property(x => x.ExecutionIssue).HasMaxLength(2000);
        b.Property(x => x.ResultHash).HasMaxLength(64);
        b.HasIndex(x => x.ExecutionDeadlineAt)
            .HasFilter(""" "Status" IN ('ReadyForFieldWork', 'ReadyWithoutFieldWork', 'AwaitingOwnerResult', 'AwaitingSettlement', 'AwaitingPayment') """);
        b.HasOne(x => x.Consultation).WithMany().HasForeignKey(x => x.ConsultationId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.RentalZone).WithMany().HasForeignKey(x => x.RentalZoneId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Zone>().WithMany().HasForeignKey(x => x.ZoneId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.CancelledById).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.ResultPublishedById).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.CompletedById).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class CropFlexAllocationConfiguration : IEntityTypeConfiguration<CropFlexAllocation>
{
    public void Configure(EntityTypeBuilder<CropFlexAllocation> b)
    {
        b.ToTable("crop_flex_allocations", t => t.HasCheckConstraint("ck_crop_flex_allocation_amount_version",
            """ "AmountVnd" > 0 AND "QuoteVersion" > 0 """));
        b.HasIndex(x => new { x.ConversionId, x.QuoteVersion }).IsUnique();
        b.HasIndex(x => x.ConversionId).IsUnique().HasFilter(""" "Status" IN ('Held', 'Consumed') """);
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
        b.HasOne(x => x.Conversion).WithMany().HasForeignKey(x => x.ConversionId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class CropConversionPlanConfiguration : IEntityTypeConfiguration<CropConversionPlan>
{
    public void Configure(EntityTypeBuilder<CropConversionPlan> b)
    {
        b.ToTable("crop_conversion_plans");
        b.HasIndex(x => new { x.ConversionId, x.Version }).IsUnique();
        b.HasOne(x => x.Conversion).WithMany().HasForeignKey(x => x.ConversionId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.AuthorId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.ReviewedById).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<OnlineConsultationReport>().WithMany().HasForeignKey(x => x.SurveyReportId).OnDelete(DeleteBehavior.Restrict);
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
        b.Property(x => x.SnapshotJson).HasColumnType("jsonb");
        b.Property(x => x.ReviewReason).HasMaxLength(2000);
    }
}

public sealed class CropConversionEstimateConfiguration : IEntityTypeConfiguration<CropConversionEstimate>
{
    public void Configure(EntityTypeBuilder<CropConversionEstimate> b)
    {
        b.ToTable("crop_conversion_estimates");
        b.HasIndex(x => new { x.ConversionId, x.Version }).IsUnique();
        b.HasIndex(x => x.ConversionId).IsUnique().HasFilter(""" "Status" IN ('Offered', 'Accepted') """);
        b.HasOne(x => x.Conversion).WithMany().HasForeignKey(x => x.ConversionId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Plan).WithMany().HasForeignKey(x => x.PlanId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Hold).WithMany().HasForeignKey(x => x.HoldId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.HoldId).IsUnique();
        b.HasIndex(x => x.ExpiresAt).HasFilter(""" "Status" = 'Offered' """);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.AcceptedById).OnDelete(DeleteBehavior.Restrict);
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
        // Preserve the exact JSON bytes used for the consent hash.
        b.Property(x => x.Sha256).HasMaxLength(64);
        b.Property(x => x.CloseReason).HasMaxLength(2000);
        b.Property(x => x.DeclineCategory).HasMaxLength(24);
        b.Property(x => x.ResponseAction).HasConversion<string>().HasMaxLength(24);
        b.Property(x => x.ResponseNote).HasMaxLength(2000);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.DeclinedById).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.ResponseById).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.PreferredEngineerId).OnDelete(DeleteBehavior.Restrict);
    }
}
