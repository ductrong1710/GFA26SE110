using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FarmMonitoring.Infrastructure.Persistence.Configurations;

public sealed class SensorReadingConfiguration : IEntityTypeConfiguration<SensorReading>
{
    public void Configure(EntityTypeBuilder<SensorReading> b)
    {
        b.ToTable("sensor_readings", t =>
        {
            t.HasCheckConstraint("CK_sensor_readings_time", "measured_at <= collected_at");
            t.HasCheckConstraint("ck_sensor_readings_purpose_job",
                "(purpose IS NULL AND installation_job_id IS NULL) OR (purpose = 'Operational' AND installation_job_id IS NULL) OR (purpose = 'PendingTimeReview' AND installation_job_id IS NULL AND offline_grant_id IS NOT NULL AND NOT is_valid) OR (purpose = 'InstallationTest' AND installation_job_id IS NOT NULL)");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id").UseIdentityByDefaultColumn();
        b.Property(x => x.SensorChannelId).HasColumnName("sensor_channel_id");
        b.Property(x => x.GatewayId).HasColumnName("gateway_id");
        b.Property(x => x.MissionId).HasColumnName("mission_id");
        b.Property(x => x.Purpose).HasColumnName("purpose").HasMaxLength(32).HasConversion<string>();
        b.Property(x => x.InstallationJobId).HasColumnName("installation_job_id");
        b.Property(x => x.OfflineGrantId).HasColumnName("offline_grant_id");
        b.Property(x => x.CollectionElapsedMilliseconds).HasColumnName("collection_elapsed_ms");
        b.Property(x => x.TimeUncertaintyMilliseconds).HasColumnName("time_uncertainty_ms");
        b.Property(x => x.TimeVerificationStatus).HasColumnName("time_verification_status").HasMaxLength(40);
        b.Property(x => x.TimeProofHash).HasColumnName("time_proof_hash").HasMaxLength(64);
        b.Property(x => x.SourceRecordKey).HasColumnName("source_record_key").HasMaxLength(150).IsRequired();
        b.Property(x => x.Value).HasColumnName("value").HasPrecision(18, 6);
        b.Property(x => x.MeasuredAt).HasColumnName("measured_at");
        b.Property(x => x.CollectedAt).HasColumnName("collected_at");
        b.Property(x => x.ReceivedAt).HasColumnName("received_at");
        b.Property(x => x.HistoricalFarmId).HasColumnName("historical_farm_id");
        b.Property(x => x.HistoricalZoneId).HasColumnName("historical_zone_id");
        b.Property(x => x.HistoricalOwnerId).HasColumnName("historical_owner_id");
        b.Property(x => x.HistoricalSensorNodeId).HasColumnName("historical_sensor_node_id");
        b.Property(x => x.HistoricalSensorSerial).HasColumnName("historical_sensor_serial").HasMaxLength(150);
        b.Property(x => x.HistoricalChannelCode).HasColumnName("historical_channel_code").HasMaxLength(100);
        b.Property(x => x.HistoricalContractId).HasColumnName("historical_contract_id");
        b.Property(x => x.HistoricalSetupId).HasColumnName("historical_setup_id");
        b.Property(x => x.HistoricalSerialId).HasColumnName("historical_serial_id");
        b.Property(x => x.HistoricalEntitlementSource).HasColumnName("historical_entitlement_source").HasMaxLength(20);
        b.Property(x => x.HistoricalEntitlementStartsAt).HasColumnName("historical_entitlement_starts_at");
        b.Property(x => x.HistoricalEntitlementEndsAt).HasColumnName("historical_entitlement_ends_at");
        b.Property(x => x.QualityStatus).HasColumnName("quality_status").HasMaxLength(50);
        b.Property(x => x.IsValid).HasColumnName("is_valid").HasDefaultValue(true);
        b.Property(x => x.ValidationError).HasColumnName("validation_error").HasMaxLength(500);
        b.HasOne(x => x.SensorChannel).WithMany().HasForeignKey(x => x.SensorChannelId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Gateway).WithMany().HasForeignKey(x => x.GatewayId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Mission).WithMany().HasForeignKey(x => x.MissionId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.InstallationJob).WithMany().HasForeignKey(x => x.InstallationJobId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.OfflineGrant).WithMany().HasForeignKey(x => x.OfflineGrantId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.SensorChannelId, x.SourceRecordKey }).IsUnique();
        b.HasIndex(x => new { x.SensorChannelId, x.MeasuredAt });
        b.HasIndex(x => new { x.Purpose, x.SensorChannelId, x.MeasuredAt });
        b.HasIndex(x => new { x.InstallationJobId, x.SensorChannelId, x.MeasuredAt });
        b.HasIndex(x => new { x.OfflineGrantId, x.CollectionElapsedMilliseconds });
        b.HasIndex(x => new { x.HistoricalOwnerId, x.HistoricalFarmId, x.HistoricalZoneId, x.MeasuredAt });
    }
}

public sealed class SerialTimeReviewConfiguration : IEntityTypeConfiguration<SerialTimeReview>
{
    public void Configure(EntityTypeBuilder<SerialTimeReview> b)
    {
        b.ToTable("serial_time_reviews", t => t.HasCheckConstraint("ck_serial_time_review_decision",
            "(approved IS NULL AND reviewed_at IS NULL AND reviewed_by_id IS NULL AND evidence IS NULL) OR " +
            "(approved IS NOT NULL AND reviewed_at IS NOT NULL AND reviewed_by_id IS NOT NULL AND evidence IS NOT NULL)"));
        b.HasKey(x => x.ReadingId);
        b.Property(x => x.ReadingId).HasColumnName("reading_id");
        b.Property(x => x.RemovedAt).HasColumnName("removed_at");
        b.Property(x => x.OriginalCollectedAt).HasColumnName("original_collected_at");
        b.Property(x => x.ObservedRoundTripMilliseconds).HasColumnName("observed_rtt_ms");
        b.Property(x => x.Proof).HasColumnName("proof").HasMaxLength(128);
        b.Property(x => x.ReviewedById).HasColumnName("reviewed_by_id");
        b.Property(x => x.ReviewedAt).HasColumnName("reviewed_at");
        b.Property(x => x.Evidence).HasColumnName("evidence").HasMaxLength(2000);
        b.Property(x => x.Approved).HasColumnName("approved");
        b.HasOne(x => x.Reading).WithOne(r => r.TimeReview).HasForeignKey<SerialTimeReview>(x => x.ReadingId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.ReviewedById).OnDelete(DeleteBehavior.Restrict);
    }
}
