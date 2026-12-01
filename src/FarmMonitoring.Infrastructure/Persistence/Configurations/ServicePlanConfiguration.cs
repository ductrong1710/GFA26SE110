using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FarmMonitoring.Infrastructure.Persistence.Configurations;
public sealed class ServicePlanConfiguration : IEntityTypeConfiguration<ServicePlan>
{
    public void Configure(EntityTypeBuilder<ServicePlan> b)
    {
        b.ToTable("service_plans", t =>
        {
            t.HasCheckConstraint("ck_service_plan_version", "version > 0");
            t.HasCheckConstraint("ck_service_plan_total", "total_vnd >= 0");
            t.HasCheckConstraint("ck_service_plan_target", "num_nonnulls(sensor_node_id, uav_id, gateway_id) <= 1");
            t.HasCheckConstraint("ck_service_plan_handling", "handling_type IN ('MAINTENANCE','REPAIR','REPLACEMENT')");
            t.HasCheckConstraint("ck_service_plan_supersedes", "supersedes_id IS NULL OR supersedes_id <> id");
            t.HasCheckConstraint("ck_service_plan_owner_decision", "(owner_approved_by_id IS NULL) = (owner_approved_at IS NULL)");
        }); b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.Id, x.JobId });
        b.Property(x => x.Id).HasColumnName("id").UseIdentityByDefaultColumn();
        b.Property(x => x.Version).HasColumnName("version");
        b.Property(x => x.HandlingType).HasColumnName("handling_type").HasMaxLength(20);
        b.Property(x => x.WarrantyEvidenceJson).HasColumnName("warranty_evidence_json").HasColumnType("jsonb");
        b.Property(x => x.ContractSnapshotJson).HasColumnName("contract_snapshot_json").HasColumnType("jsonb");
        b.Property(x => x.OwnerApprovedById).HasColumnName("owner_approved_by_id");
        b.Property(x => x.OwnerApprovedAt).HasColumnName("owner_approved_at");
        b.Property(x => x.ExecutedAt).HasColumnName("executed_at");
        b.Property(x => x.SupersedesId).HasColumnName("supersedes_id");
        b.HasOne<User>().WithMany().HasForeignKey(x => x.OwnerApprovedById).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ServicePlan>().WithMany().HasForeignKey(x => new { x.SupersedesId, x.JobId })
            .HasPrincipalKey(x => new { x.Id, x.JobId }).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.JobId, x.Version }).IsUnique();
        b.Property(x => x.JobId).HasColumnName("job_id");
        b.Property(x => x.OldAssignmentId).HasColumnName("old_assignment_id");
        b.Property(x => x.SensorNodeId).HasColumnName("sensor_node_id");
        b.Property(x => x.UavId).HasColumnName("uav_id");
        b.Property(x => x.GatewayId).HasColumnName("gateway_id");
        b.Property(x => x.TechnicianId).HasColumnName("technician_id");
        b.Property(x => x.ReviewerId).HasColumnName("reviewer_id");
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.ReviewedAt).HasColumnName("reviewed_at");
        b.Property(x => x.Note).HasColumnName("note").HasMaxLength(2000);
        b.Property(x => x.ReviewNote).HasColumnName("review_note").HasMaxLength(2000);
        b.Property(x => x.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.PriceLinesJson).HasColumnName("price_lines_json").HasColumnType("jsonb");
        b.Property(x => x.EvidenceJson).HasColumnName("evidence_json").HasColumnType("jsonb");
        b.Property(x => x.TotalVnd).HasColumnName("total_vnd").HasPrecision(18,2);
        b.HasOne(x => x.Job).WithMany().HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<RentalDeviceAssignment>().WithMany().HasForeignKey(x => x.OldAssignmentId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.TechnicianId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.ReviewerId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<SensorNode>().WithMany().HasForeignKey(x => x.SensorNodeId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Uav>().WithMany().HasForeignKey(x => x.UavId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Gateway>().WithMany().HasForeignKey(x => x.GatewayId).OnDelete(DeleteBehavior.Restrict);
        const string active = "status IN ('PROPOSED','AWAITING_OWNER','APPROVED')";
        b.HasIndex(x => x.JobId).IsUnique().HasFilter(active);
    }
}
