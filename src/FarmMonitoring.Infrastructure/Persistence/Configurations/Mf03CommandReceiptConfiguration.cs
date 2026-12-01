using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
namespace FarmMonitoring.Infrastructure.Persistence.Configurations;
public sealed class Mf03CommandReceiptConfiguration : IEntityTypeConfiguration<Mf03CommandReceipt>
{
    public void Configure(EntityTypeBuilder<Mf03CommandReceipt> b)
    {
        b.ToTable("mf03_command_receipts", t =>
        {
            t.HasCheckConstraint("ck_mf03_receipt_key", "length(request_key) BETWEEN 8 AND 100 AND request_key !~ '[[:cntrl:]]' AND length(btrim(operation)) > 0");
            t.HasCheckConstraint("ck_mf03_receipt_hash", "payload_hash ~ '^[0-9A-Fa-f]{64}$'");
            t.HasCheckConstraint("ck_mf03_receipt_success", "status_code BETWEEN 200 AND 299");
        }); b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id").UseIdentityByDefaultColumn();
        b.Property(x => x.ActorId).HasColumnName("actor_id");
        b.Property(x => x.Operation).HasColumnName("operation").HasMaxLength(250);
        b.Property(x => x.RequestKey).HasColumnName("request_key").HasMaxLength(100);
        b.Property(x => x.PayloadHash).HasColumnName("payload_hash").HasMaxLength(64);
        b.Property(x => x.Reference).HasColumnName("reference").HasMaxLength(500);
        b.Property(x => x.RoleSignature).HasColumnName("role_signature").HasMaxLength(500);
        b.Property(x => x.StatusCode).HasColumnName("status_code");
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.HasOne<User>().WithMany().HasForeignKey(x => x.ActorId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.ActorId, x.Operation, x.RequestKey }).IsUnique();
    }
}
