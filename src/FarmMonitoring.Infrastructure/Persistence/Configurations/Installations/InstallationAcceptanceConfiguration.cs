using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FarmMonitoring.Infrastructure.Persistence.Configurations;

public sealed class InstallationAcceptanceConfiguration : IEntityTypeConfiguration<InstallationAcceptance>
{
    public void Configure(EntityTypeBuilder<InstallationAcceptance> b)
    {
        b.ToTable("installation_acceptances", t => t.HasCheckConstraint("ck_installation_acceptance_decision",
            "(\"Outcome\" = 'Open' AND \"DecidedAt\" IS NULL AND \"DecidedById\" IS NULL) OR " +
            "(\"Outcome\" IN ('Accepted', 'Disputed') AND \"DecidedAt\" IS NOT NULL AND \"DecidedById\" IS NOT NULL)"));
        b.HasIndex(x => x.ReportId).IsUnique();
        b.HasIndex(x => x.JobId).IsUnique().HasFilter("\"Outcome\" = 'Open'");
        b.HasOne(x => x.Job).WithMany().HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Report).WithMany().HasForeignKey(x => x.ReportId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.DecidedById).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.ResolvedById).OnDelete(DeleteBehavior.Restrict);
        b.Property(x => x.Outcome).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.Resolution).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.ConfirmationText).HasMaxLength(1000);
        b.Property(x => x.CustomerNote).HasMaxLength(2000);
        b.Property(x => x.ResolutionNote).HasMaxLength(2000);
        b.Property(x => x.ImagesJson).HasColumnType("jsonb");
    }
}
