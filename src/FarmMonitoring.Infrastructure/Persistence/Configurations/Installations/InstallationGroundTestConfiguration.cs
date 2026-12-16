using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FarmMonitoring.Infrastructure.Persistence.Configurations;

public sealed class InstallationGroundTestConfiguration :
    IEntityTypeConfiguration<InstallationGroundTestSession>,
    IEntityTypeConfiguration<InstallationGroundTestBatch>,
    IEntityTypeConfiguration<InstallationGroundTestRecord>
{
    public void Configure(EntityTypeBuilder<InstallationGroundTestSession> b)
    {
        b.ToTable("installation_ground_test_sessions", t =>
        {
            t.HasCheckConstraint("ck_ground_duration", "\"ExpiresAt\" > \"CreatedAt\"");
            t.HasCheckConstraint("ck_ground_state", """ "State" IN ('PREPARED','RUNNING','SYNCING','VERIFIED','FAILED','EXPIRED','CANCELLED','INVALIDATED') """);
        });
        b.Property(x => x.State).HasConversion<string>().IsConcurrencyToken();
        b.Property(x => x.SnapshotJson).HasColumnType("jsonb");
        b.HasIndex(x => x.ExecutionId).IsUnique();
        b.HasIndex(x => x.GatewayId).IsUnique().HasFilter(""" "SealedAt" IS NULL AND "State" IN ('PREPARED','RUNNING','SYNCING') """);
        b.HasIndex(x => new { x.JobId, x.CreatedAt });
        b.HasOne<InstallationJob>().WithMany().HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<InstallationTrip>().WithMany().HasForeignKey(x => x.TripId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Gateway>().WithMany().HasForeignKey(x => x.GatewayId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<InstallationGroundTestSession>().WithMany().HasForeignKey(x => x.RetryOf).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<InstallationGroundTestBatch> b)
    {
        b.ToTable("installation_ground_test_batches");
        b.HasAlternateKey(x => new { x.SessionId, x.RequestId });
        b.HasOne<InstallationGroundTestSession>().WithMany().HasForeignKey(x => x.SessionId).OnDelete(DeleteBehavior.Restrict);
        b.Property(x => x.ReceiptJson).HasColumnType("jsonb");
    }

    public void Configure(EntityTypeBuilder<InstallationGroundTestRecord> b)
    {
        b.ToTable("installation_ground_test_records", t =>
            t.HasCheckConstraint("ck_ground_sequence", """ "Sequence" BETWEEN 1 AND 4294967295 """));
        b.HasOne<InstallationGroundTestBatch>().WithMany().HasForeignKey(x => new { x.SessionId, x.RequestId })
            .HasPrincipalKey(x => new { x.SessionId, x.RequestId }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<GatewaySensorRegistration>().WithMany().HasForeignKey(x => x.RegistrationId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.RegistrationId, x.Sequence }).IsUnique();
        b.HasIndex(x => x.SampleKey).IsUnique();
        b.Property(x => x.PayloadJson).HasColumnType("jsonb");
    }
}
