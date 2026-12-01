using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FarmMonitoring.Infrastructure.Persistence.Configurations;
public sealed class ServiceSupplyRequestConfiguration : IEntityTypeConfiguration<ServiceSupplyRequest>
{
    public void Configure(EntityTypeBuilder<ServiceSupplyRequest> b)
    {
        b.ToTable("service_supply_requests", t =>
        {
            t.HasCheckConstraint("ck_service_supply_revision", "revision > 0");
            t.HasCheckConstraint("ck_service_supply_status", "status IN ('REQUESTED','APPROVED','RECEIVED','CONSUMED','REJECTED','CANCELLED','RETURNED')");
        }); b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id").UseIdentityByDefaultColumn();
        b.Property(x => x.JobId).HasColumnName("job_id");
        b.Property(x => x.PlanId).HasColumnName("plan_id");
        b.Property(x => x.TechnicianId).HasColumnName("technician_id");
        b.Property(x => x.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(30);
        b.Property(x => x.Revision).HasColumnName("revision");
        b.Property(x => x.Note).HasColumnName("note").HasMaxLength(4000);
        b.Property(x => x.ReviewNote).HasColumnName("review_note").HasMaxLength(4000);
        b.Property(x => x.ReviewedById).HasColumnName("reviewed_by_id");
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.ReviewedAt).HasColumnName("reviewed_at");
        b.Property(x => x.ReceivedAt).HasColumnName("received_at");
        b.Property(x => x.ReturnedAt).HasColumnName("returned_at");
        b.HasOne<ServiceJob>().WithMany().HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ServicePlan>().WithMany().HasForeignKey(x => new { x.PlanId, x.JobId })
            .HasPrincipalKey(x => new { x.Id, x.JobId }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.TechnicianId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.ReviewedById).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.PlanId).IsUnique().HasFilter("status IN ('REQUESTED','APPROVED','RECEIVED')");
    }
}
