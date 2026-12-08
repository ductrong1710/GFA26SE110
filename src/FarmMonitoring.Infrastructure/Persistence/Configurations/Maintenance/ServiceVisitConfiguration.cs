using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FarmMonitoring.Infrastructure.Persistence.Configurations;

internal sealed class ServiceVisitConfiguration : IEntityTypeConfiguration<ServiceVisit>, IEntityTypeConfiguration<ServiceVisitItem>, IEntityTypeConfiguration<ServiceVisitNeed>
{
    public void Configure(EntityTypeBuilder<ServiceVisit> b)
    {
        b.ToTable("service_visits");
        b.HasKey(x => new { x.JobId, x.Number });
        b.Property(x => x.JobId).HasColumnName("job_id");
        b.Property(x => x.Number).HasColumnName("number");
        b.Property(x => x.TechnicianId).HasColumnName("technician_id");
        b.Property(x => x.DepartureAt).HasColumnName("departure_at");
        b.Property(x => x.ScheduledAt).HasColumnName("scheduled_at");
        b.Property(x => x.ScheduledEndAt).HasColumnName("scheduled_end_at");
        b.Property(x => x.StoppedAt).HasColumnName("stopped_at");
        b.Property(x => x.CompletedWork).HasColumnName("completed_work").HasMaxLength(2000);
        b.Property(x => x.RemainingWork).HasColumnName("remaining_work").HasMaxLength(2000);
        b.Property(x => x.StopReason).HasColumnName("stop_reason").HasMaxLength(2000);
        b.Property(x => x.MaterialsNeeded).HasColumnName("materials_needed").HasMaxLength(2000);
        b.Property(x => x.ProposedAt).HasColumnName("proposed_at");
        b.Property(x => x.ReturnedAt).HasColumnName("returned_at");
        b.HasOne<ServiceJob>().WithMany().HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.TechnicianId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<ServiceVisitNeed> b)
    {
        b.ToTable("service_visit_needs", t => t.HasCheckConstraint("ck_service_visit_need_quantity", "quantity > 0"));
        b.HasKey(x => new { x.JobId, x.VisitNumber, x.ProductId });
        b.Property(x => x.JobId).HasColumnName("job_id");
        b.Property(x => x.VisitNumber).HasColumnName("visit_number");
        b.Property(x => x.ProductId).HasColumnName("product_id");
        b.Property(x => x.Quantity).HasColumnName("quantity");
        b.HasOne<ServiceVisit>().WithMany(v => v.Needs).HasForeignKey(x => new { x.JobId, x.VisitNumber }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<InventoryDeviceType>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<ServiceVisitItem> b)
    {
        b.ToTable("service_visit_items");
        b.HasKey(x => new { x.JobId, x.VisitNumber, x.DeviceId });
        b.Property(x => x.JobId).HasColumnName("job_id");
        b.Property(x => x.VisitNumber).HasColumnName("visit_number");
        b.Property(x => x.DeviceId).HasColumnName("device_id");
        b.Property(x => x.IssueMovementId).HasColumnName("issue_movement_id");
        b.Property(x => x.Disposition).HasColumnName("disposition").HasMaxLength(20);
        b.Property(x => x.ReceiptMovementId).HasColumnName("receipt_movement_id");
        b.Property(x => x.ReceiptEvidence).HasColumnName("receipt_evidence").HasMaxLength(900);
        b.HasOne<StockMovement>().WithMany().HasForeignKey(x => x.ReceiptMovementId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.ReceiptMovementId).IsUnique();
        b.Property(x => x.Note).HasColumnName("note").HasMaxLength(1000);
        b.HasOne<ServiceVisit>().WithMany(x => x.Items).HasForeignKey(x => new { x.JobId, x.VisitNumber }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<InventoryDevice>().WithMany().HasForeignKey(x => x.DeviceId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<StockMovement>().WithMany().HasForeignKey(x => x.IssueMovementId).OnDelete(DeleteBehavior.Restrict);
    }
}
