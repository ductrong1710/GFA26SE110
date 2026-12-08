using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FarmMonitoring.Infrastructure.Persistence.Configurations;

internal sealed class ServiceMaterialConfiguration : IEntityTypeConfiguration<ServiceMaterialRequest>,
    IEntityTypeConfiguration<ServiceMaterialVersion>, IEntityTypeConfiguration<ServiceMaterialLine>,
    IEntityTypeConfiguration<ServiceMaterialDecision>, IEntityTypeConfiguration<ServiceMaterialSerial>,
    IEntityTypeConfiguration<ServiceMaterialDisposition>
{
    public void Configure(EntityTypeBuilder<ServiceMaterialDisposition> b)
    {
        b.ToTable("service_material_dispositions");
        b.HasKey(x => x.RequestId);
        b.Property(x => x.RequestId).HasColumnName("request_id").ValueGeneratedNever();
        b.Property(x => x.Kind).HasColumnName("kind").HasConversion<string>().HasMaxLength(32);
        b.Property(x => x.ActorId).HasColumnName("actor_id");
        b.Property(x => x.RecordedAt).HasColumnName("recorded_at");
        b.Property(x => x.Reason).HasColumnName("reason").HasMaxLength(2000);
        b.HasOne<ServiceMaterialRequest>().WithOne().HasForeignKey<ServiceMaterialDisposition>(x => x.RequestId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.ActorId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<ServiceMaterialRequest> b)
    {
        b.ToTable("service_material_requests", t => t.HasCheckConstraint("ck_service_material_request", "revision > 0 AND btrim(client_request_id) <> ''"));
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.JobId).HasColumnName("job_id");
        b.Property(x => x.VisitNumber).HasColumnName("visit_number").HasDefaultValue(1);
        b.Property(x => x.ClientRequestId).HasColumnName("client_request_id").HasMaxLength(100);
        b.Property(x => x.Revision).HasColumnName("revision").IsConcurrencyToken();
        b.Property(x => x.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(24);
        b.HasOne<ServiceJob>().WithMany().HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.JobId, x.ClientRequestId }).IsUnique();
    }

    public void Configure(EntityTypeBuilder<ServiceMaterialVersion> b)
    {
        b.ToTable("service_material_versions", t => t.HasCheckConstraint("ck_service_material_version", "version > 0 AND btrim(reason) <> ''"));
        b.HasKey(x => new { x.RequestId, x.Version });
        b.Property(x => x.RequestId).HasColumnName("request_id");
        b.Property(x => x.Version).HasColumnName("version");
        b.Property(x => x.Reason).HasColumnName("reason").HasMaxLength(2000);
        b.Property(x => x.SubmittedById).HasColumnName("submitted_by_id");
        b.Property(x => x.SubmittedAt).HasColumnName("submitted_at").HasDefaultValueSql("CURRENT_TIMESTAMP");
        b.HasOne<ServiceMaterialRequest>().WithMany().HasForeignKey(x => x.RequestId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.SubmittedById).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<ServiceMaterialLine> b)
    {
        b.ToTable("service_material_lines", t => t.HasCheckConstraint("ck_service_material_quantity", "quantity > 0"));
        b.HasKey(x => new { x.RequestId, x.Version, x.ProductId });
        b.Property(x => x.RequestId).HasColumnName("request_id");
        b.Property(x => x.Version).HasColumnName("version");
        b.Property(x => x.ProductId).HasColumnName("product_id");
        b.Property(x => x.Quantity).HasColumnName("quantity");
        b.HasOne<ServiceMaterialVersion>().WithMany().HasForeignKey(x => new { x.RequestId, x.Version }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<InventoryDeviceType>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<ServiceMaterialDecision> b)
    {
        b.ToTable("service_material_decisions", t => t.HasCheckConstraint("ck_service_material_review",
            "stage IN ('Quantity', 'Issue') AND (approved OR btrim(note) <> '')"));
        b.HasKey(x => new { x.RequestId, x.Version, x.Stage });
        b.Property(x => x.RequestId).HasColumnName("request_id");
        b.Property(x => x.Version).HasColumnName("version");
        b.Property(x => x.Stage).HasColumnName("stage").HasConversion<string>().HasMaxLength(16);
        b.Property(x => x.Approved).HasColumnName("approved");
        b.Property(x => x.Note).HasColumnName("note").HasMaxLength(2000);
        b.Property(x => x.ReviewedById).HasColumnName("reviewed_by_id");
        b.Property(x => x.ReviewedAt).HasColumnName("reviewed_at").HasDefaultValueSql("CURRENT_TIMESTAMP");
        b.HasOne<ServiceMaterialVersion>().WithMany().HasForeignKey(x => new { x.RequestId, x.Version }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.ReviewedById).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<ServiceMaterialSerial> b)
    {
        b.ToTable("service_material_serials");
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.RequestId).HasColumnName("request_id");
        b.Property(x => x.Version).HasColumnName("version");
        b.Property(x => x.ProductId).HasColumnName("product_id");
        b.Property(x => x.InventoryDeviceId).HasColumnName("inventory_device_id");
        b.Property(x => x.SelectedById).HasColumnName("selected_by_id");
        b.Property(x => x.SelectedAt).HasColumnName("selected_at").HasDefaultValueSql("CURRENT_TIMESTAMP");
        b.Property(x => x.ReleasedAt).HasColumnName("released_at");
        b.HasOne<ServiceMaterialLine>().WithMany().HasForeignKey(x => new { x.RequestId, x.Version, x.ProductId }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<InventoryDevice>().WithMany().HasForeignKey(x => x.InventoryDeviceId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.SelectedById).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.RequestId, x.Version, x.InventoryDeviceId }).IsUnique();
        b.HasIndex(x => x.InventoryDeviceId).IsUnique().HasFilter("released_at IS NULL").HasDatabaseName("ux_service_material_active_serial");
    }
}
