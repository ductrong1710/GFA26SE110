using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FarmMonitoring.Infrastructure.Persistence.Configurations;

public sealed class InstallationTestAttemptConfiguration : IEntityTypeConfiguration<InstallationTestAttempt>
{
    public void Configure(EntityTypeBuilder<InstallationTestAttempt> builder)
    {
        builder.ToTable("installation_test_attempts", t => t.HasCheckConstraint("ck_test_attempt_work_source", """num_nonnulls("InstallationJobId","ServicePlanId") = 1"""));
        builder.HasOne(x => x.ServicePlan).WithMany().HasForeignKey(x => x.ServicePlanId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => new { x.ServicePlanId, x.Number }).IsUnique();
        builder.HasKey(attempt => attempt.Id);
        builder.HasOne<InstallationJob>().WithMany().HasForeignKey(attempt => attempt.InstallationJobId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Farm>().WithMany().HasForeignKey(attempt => attempt.FarmId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(attempt => attempt.TechnicianId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(attempt => new { attempt.InstallationJobId, attempt.Number }).IsUnique();
        builder.HasIndex(attempt => attempt.ExecutionId).IsUnique();
        builder.HasIndex(attempt => attempt.SyncDeadlineAt);
        builder.Property(attempt => attempt.State).HasConversion<string>().HasMaxLength(30);
        builder.Property(attempt => attempt.SnapshotJson).HasColumnType("jsonb");
        builder.Property(attempt => attempt.SyncHistoryJson).HasColumnType("jsonb");
        builder.Property(attempt => attempt.ResultsJson).HasColumnType("jsonb");
        builder.Property(attempt => attempt.Version).IsRowVersion();
    }
}
