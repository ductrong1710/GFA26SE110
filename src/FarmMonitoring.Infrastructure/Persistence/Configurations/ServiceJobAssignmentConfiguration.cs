using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FarmMonitoring.Infrastructure.Persistence.Configurations;
public sealed class ServiceJobAssignmentConfiguration : IEntityTypeConfiguration<ServiceJobAssignment>
{
    public void Configure(EntityTypeBuilder<ServiceJobAssignment> b)
    {
        b.ToTable("service_job_assignments", t =>
        {
            t.HasCheckConstraint("ck_service_assignment_sequence", "sequence > 0");
            t.HasCheckConstraint("ck_service_assignment_schedule", "scheduled_at < scheduled_end_at AND (departure_at IS NULL OR departure_at <= scheduled_at) AND (return_at IS NULL OR return_at >= scheduled_end_at)");
            t.HasCheckConstraint("ck_service_assignment_decision", "decision IN ('PENDING','ACCEPTED','REJECTED','SUPERSEDED','LEGACY') AND (NOT is_current OR decision IN ('PENDING','ACCEPTED','LEGACY'))");
            t.HasCheckConstraint("ck_service_assignment_response", "(decision NOT IN ('ACCEPTED','REJECTED') OR (decided_at IS NOT NULL AND decided_at >= assigned_at)) AND (decision <> 'REJECTED' OR length(btrim(note)) > 0)");
        }); b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id").UseIdentityByDefaultColumn();
        b.Property(x => x.JobId).HasColumnName("job_id");
        b.Property(x => x.Sequence).HasColumnName("sequence");
        b.Property(x => x.TechnicianId).HasColumnName("technician_id");
        b.Property(x => x.IsCurrent).HasColumnName("is_current");
        b.Property(x => x.Decision).HasColumnName("decision").HasConversion<string>().HasMaxLength(30);
        b.Property(x => x.AssignedById).HasColumnName("assigned_by_id");
        b.Property(x => x.IsLegacyImport).HasColumnName("is_legacy_import");
        b.Property(x => x.AssignedAt).HasColumnName("assigned_at");
        b.Property(x => x.DecidedAt).HasColumnName("decided_at");
        b.Property(x => x.Note).HasColumnName("note").HasMaxLength(4000);
        b.Property(x => x.ScheduledAt).HasColumnName("scheduled_at");
        b.Property(x => x.ScheduledEndAt).HasColumnName("scheduled_end_at");
        b.Property(x => x.DepartureAt).HasColumnName("departure_at");
        b.Property(x => x.ReturnAt).HasColumnName("return_at");
        b.HasOne<ServiceJob>().WithMany().HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.TechnicianId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.AssignedById).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.JobId, x.Sequence }).IsUnique();
        b.HasIndex(x => x.JobId).IsUnique().HasFilter("is_current");
        b.HasIndex(x => new { x.JobId, x.TechnicianId }).HasFilter("decision = 'REJECTED'");
    }
}
