using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FarmMonitoring.Infrastructure.Persistence.Configurations;

public sealed class OfflineCollectionGrantConfiguration : IEntityTypeConfiguration<OfflineCollectionGrant>
{
    public void Configure(EntityTypeBuilder<OfflineCollectionGrant> b)
    {
        b.ToTable("offline_collection_grants", t =>
        {
            t.HasCheckConstraint("ck_offline_grants_time", "issued_at <= expires_at AND anchor_utc <= issued_at");
            t.HasCheckConstraint("ck_offline_grants_plan_revision", "plan_revision >= 0");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.GatewayId).HasColumnName("gateway_id");
        b.Property(x => x.MissionId).HasColumnName("mission_id");
        b.Property(x => x.FarmId).HasColumnName("farm_id");
        b.Property(x => x.BootSessionId).HasColumnName("boot_session_id");
        b.Property(x => x.TimeAnchorId).HasColumnName("time_anchor_id");
        b.Property(x => x.AnchorServerReceivedAt).HasColumnName("anchor_server_received_at");
        b.Property(x => x.AnchorServerSentAt).HasColumnName("anchor_server_sent_at");
        b.Property(x => x.AnchorUtc).HasColumnName("anchor_utc");
        b.Property(x => x.IssuedAt).HasColumnName("issued_at");
        b.Property(x => x.ExpiresAt).HasColumnName("expires_at");
        b.Property(x => x.PlanRevision).HasColumnName("plan_revision");
        b.Property(x => x.LaunchSession).HasColumnName("launch_session").HasMaxLength(100).IsRequired();
        b.Property(x => x.ScopeJson).HasColumnName("scope_json").HasColumnType("text").IsRequired();
        b.Property(x => x.EntitlementSnapshotJson).HasColumnName("entitlement_snapshot_json").HasColumnType("text").IsRequired();
        b.Property(x => x.ScopeRevocationsJson).HasColumnName("scope_revocations_json").HasColumnType("text").IsRequired();
        b.Property(x => x.KeyNonce).HasColumnName("key_nonce").HasMaxLength(64).IsRequired();
        b.Property(x => x.RevokedAt).HasColumnName("revoked_at");
        b.HasOne(x => x.Gateway).WithMany().HasForeignKey(x => x.GatewayId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Mission).WithMany().HasForeignKey(x => x.MissionId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.GatewayId, x.BootSessionId, x.MissionId, x.TimeAnchorId }).IsUnique();
        b.HasIndex(x => new { x.MissionId, x.IssuedAt });
        b.HasIndex(x => x.ExpiresAt);
    }
}
