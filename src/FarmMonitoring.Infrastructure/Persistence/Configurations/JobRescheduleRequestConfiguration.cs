using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FarmMonitoring.Infrastructure.Persistence.Configurations;
public sealed class JobRescheduleRequestConfiguration : IEntityTypeConfiguration<JobRescheduleRequest>
{
    public void Configure(EntityTypeBuilder<JobRescheduleRequest> b)
    {
        b.ToTable("job_reschedule_requests", t =>
        {
            t.HasCheckConstraint("ck_job_reschedule_requests", "(service_job_id IS NULL) <> (installation_job_id IS NULL)");
            t.HasCheckConstraint("ck_reschedule_revision", "revision > 0 AND (original_job_revision IS NULL OR original_job_revision > 0)");
            t.HasCheckConstraint("ck_reschedule_reason", "length(btrim(reason)) > 0");
            t.HasCheckConstraint("ck_reschedule_old_schedule", "old_scheduled_at < old_scheduled_end_at AND (old_departure_at IS NULL OR old_departure_at <= old_scheduled_at) AND (old_return_at IS NULL OR old_return_at >= old_scheduled_end_at)");
            t.HasCheckConstraint("ck_reschedule_review", "status IN ('PENDING','APPROVED','REJECTED') AND ((status = 'PENDING' AND reviewed_by_id IS NULL AND reviewed_at IS NULL) OR (status <> 'PENDING' AND reviewed_by_id IS NOT NULL AND reviewed_at IS NOT NULL AND reviewed_at >= created_at AND review_note IS NOT NULL AND length(btrim(review_note)) > 0))");
            t.HasCheckConstraint("ck_reschedule_new_schedule", "(status <> 'APPROVED' AND scheduled_at IS NULL AND scheduled_end_at IS NULL AND departure_at IS NULL AND return_at IS NULL) OR (status = 'APPROVED' AND scheduled_at IS NOT NULL AND scheduled_end_at IS NOT NULL AND scheduled_at >= earliest_at AND scheduled_at < scheduled_end_at AND (departure_at IS NULL OR departure_at <= scheduled_at) AND (return_at IS NULL OR return_at >= scheduled_end_at))");
        }); b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id").UseIdentityByDefaultColumn();
        b.Property(x => x.ServiceJobId).HasColumnName("service_job_id");
        b.Property(x => x.InstallationJobId).HasColumnName("installation_job_id");
        b.Property(x => x.TechnicianId).HasColumnName("technician_id");
        b.Property(x => x.Revision).HasColumnName("revision");
        b.Property(x => x.OriginalJobRevision).HasColumnName("original_job_revision");
        b.Property(x => x.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(30);
        b.Property(x => x.Reason).HasColumnName("reason").HasMaxLength(4000);
        b.Property(x => x.EvidenceJson).HasColumnName("evidence_json").HasColumnType("jsonb");
        b.Property(x => x.EarliestAt).HasColumnName("earliest_at");
        b.Property(x => x.OldScheduledAt).HasColumnName("old_scheduled_at");
        b.Property(x => x.OldScheduledEndAt).HasColumnName("old_scheduled_end_at");
        b.Property(x => x.OldDepartureAt).HasColumnName("old_departure_at");
        b.Property(x => x.OldReturnAt).HasColumnName("old_return_at");
        b.Property(x => x.ScheduledAt).HasColumnName("scheduled_at");
        b.Property(x => x.ScheduledEndAt).HasColumnName("scheduled_end_at");
        b.Property(x => x.DepartureAt).HasColumnName("departure_at");
        b.Property(x => x.ReturnAt).HasColumnName("return_at");
        b.Property(x => x.ReviewedById).HasColumnName("reviewed_by_id");
        b.Property(x => x.ReviewNote).HasColumnName("review_note").HasMaxLength(4000);
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.ReviewedAt).HasColumnName("reviewed_at");
        b.HasOne<ServiceJob>().WithMany().HasForeignKey(x => x.ServiceJobId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<InstallationJob>().WithMany().HasForeignKey(x => x.InstallationJobId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.TechnicianId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.ReviewedById).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.ServiceJobId).IsUnique().HasFilter("status = 'PENDING' AND service_job_id IS NOT NULL");
        b.HasIndex(x => x.InstallationJobId).IsUnique().HasFilter("status = 'PENDING' AND installation_job_id IS NOT NULL");
    }
}
