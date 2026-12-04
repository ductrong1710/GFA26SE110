using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FarmMonitoring.Infrastructure.Persistence.Configurations;

public sealed class SiteVisitConfiguration : IEntityTypeConfiguration<SiteVisitProposal>, IEntityTypeConfiguration<SiteVisitPayment>, IEntityTypeConfiguration<SiteVisitBill>
{
    public void Configure(EntityTypeBuilder<SiteVisitProposal> b)
    {
        b.ToTable("site_visit_proposals", t =>
        {
            t.HasCheckConstraint("ck_site_visit_work_status", "work_status IS NULL OR work_status IN ('WAITING_DEPARTURE','TRAVELING','SURVEYING','WAITING_RETURN','RETURNING','COMPLETED')");
            t.HasCheckConstraint("ck_site_visit_return_timestamps", "(return_started_at IS NULL OR (departed_at IS NOT NULL AND return_started_at >= departed_at)) AND (returned_at IS NULL OR (return_started_at IS NOT NULL AND returned_at >= return_started_at))");
            t.HasCheckConstraint("ck_site_visit_work_timestamps", "(departed_at IS NULL OR \"ScheduledAt\" IS NOT NULL) AND (arrived_at IS NULL OR departed_at IS NOT NULL) AND (survey_started_at IS NULL OR arrived_at IS NOT NULL) AND (survey_completed_at IS NULL OR survey_started_at IS NOT NULL)");
        });
        b.Property(x => x.PreparationReason).HasMaxLength(1000);
        b.Property(x => x.OfficeMapsUrl).HasColumnName("office_maps_url").HasMaxLength(2048);
        b.Property(x => x.GardenAddress).HasColumnName("garden_address").HasMaxLength(500);
        b.Property(x => x.VisitNotes).HasColumnName("visit_notes").HasMaxLength(1000);
        b.Property(x => x.WorkStatus).HasColumnName("work_status").HasMaxLength(32);
        b.Property(x => x.DepartedAt).HasColumnName("departed_at");
        b.Property(x => x.ArrivedAt).HasColumnName("arrived_at");
        b.Property(x => x.SurveyStartedAt).HasColumnName("survey_started_at");
        b.Property(x => x.SurveyCompletedAt).HasColumnName("survey_completed_at");
        b.Property(x => x.SurveyDurationMinutes).HasColumnName("survey_duration_minutes");
        b.Property(x => x.ReturnDurationSeconds).HasColumnName("return_duration_seconds");
        b.Property(x => x.ExpectedReturnAt).HasColumnName("expected_return_at");
        b.Property(x => x.ReturnStartedAt).HasColumnName("return_started_at");
        b.Property(x => x.ReturnedAt).HasColumnName("returned_at");
        b.Property(x => x.AffectedAt).HasColumnName("affected_at");
        b.Property(x => x.WorkEngineerId).HasColumnName("work_engineer_id");
        b.Property(x => x.WorkIssue).HasColumnName("work_issue").HasMaxLength(1000);
        b.Property(x => x.InheritedPaymentProposalId).HasColumnName("inherited_payment_proposal_id");
        b.Property(x => x.ArrivalEvidenceJson).HasColumnName("arrival_evidence_json").HasColumnType("jsonb");
        b.HasIndex(x => new { x.ConsultationId, x.Revision }).IsUnique();
        b.HasOne(x => x.Consultation).WithMany().HasForeignKey(x => x.ConsultationId).OnDelete(DeleteBehavior.Restrict);
        b.Property(x => x.DistanceKm).HasPrecision(9, 2);
        b.Property(x => x.PricingSnapshotJson).HasColumnName("pricing_snapshot_json").HasColumnType("jsonb");
        b.Property(x => x.RouteSnapshotJson).HasColumnType("jsonb");
        b.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedBy).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.ReviewedBy).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.ScheduledBy).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<SiteVisitPayment> b)
    {
        b.ToTable("site_visit_payments");
        b.HasKey(x => x.ProposalId);
        b.HasOne<SiteVisitProposal>().WithOne(x => x.Payment).HasForeignKey<SiteVisitPayment>(x => x.ProposalId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.VerifiedBy).OnDelete(DeleteBehavior.Restrict);
        b.Property(x => x.Source).HasMaxLength(32).HasDefaultValue("MANUAL");
        b.HasOne<PayOsTransaction>().WithOne().HasForeignKey<SiteVisitPayment>(x => x.PayOsTransactionId)
            .OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<SiteVisitBill> b)
    {
        b.ToTable("site_visit_bills");
        b.HasKey(x => x.ProposalId);
        b.Property(x => x.ImagesJson).HasColumnType("jsonb");
        b.HasOne<SiteVisitPayment>().WithOne(x => x.Bill).HasForeignKey<SiteVisitBill>(x => x.ProposalId).OnDelete(DeleteBehavior.Restrict);
    }
}
