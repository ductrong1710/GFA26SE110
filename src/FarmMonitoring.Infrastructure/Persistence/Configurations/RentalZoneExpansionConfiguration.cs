using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FarmMonitoring.Infrastructure.Persistence.Configurations;

public sealed class RentalZoneExpansionConfiguration : IEntityTypeConfiguration<RentalZoneExpansion>
{
    public void Configure(EntityTypeBuilder<RentalZoneExpansion> b)
    {
        b.ToTable("rental_zone_expansions", table => table.HasCheckConstraint("ck_zone_expansion_duration",
            """ "RequestedMonths" >= 0 AND "RequestedDays" >= 0 AND ("RequestedMonths" > 0 OR "RequestedDays" > 0) """));
        b.HasIndex(x => x.ConsultationId).IsUnique();
        b.HasIndex(x => x.ProposalId).IsUnique();
        b.HasIndex(x => x.ZoneId).IsUnique();
        b.HasOne(x => x.Consultation).WithMany().HasForeignKey(x => x.ConsultationId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Rental).WithMany().HasForeignKey(x => x.ElectronicRentalId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Proposal).WithMany().HasForeignKey(x => x.ProposalId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Zone).WithMany().HasForeignKey(x => x.ZoneId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Acceptance).WithMany().HasForeignKey(x => x.AcceptanceId).OnDelete(DeleteBehavior.Restrict);
        b.Property(x => x.ZoneName).HasMaxLength(150);
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(30);
        b.Property(x => x.Note).HasMaxLength(2000);
    }
}

public sealed class RentalZoneExpansionQuoteConfiguration : IEntityTypeConfiguration<RentalZoneExpansionQuote>
{
    public void Configure(EntityTypeBuilder<RentalZoneExpansionQuote> b)
    {
        b.ToTable("rental_zone_expansion_quotes");
        b.HasIndex(x => new { x.ExpansionId, x.Kind, x.Version }).IsUnique();
        b.HasOne(x => x.Expansion).WithMany().HasForeignKey(x => x.ExpansionId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<DeviceProposal>().WithMany().HasForeignKey(x => x.ProposalId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<RentalStockHold>().WithMany().HasForeignKey(x => x.HoldId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<InstallationAcceptance>().WithMany().HasForeignKey(x => x.AcceptanceId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<RentalTermsVersion>().WithMany().HasForeignKey(x => x.TermsVersionId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.AcceptedById).OnDelete(DeleteBehavior.Restrict);
        b.Property(x => x.Kind).HasConversion<string>().HasMaxLength(12);
        b.Property(x => x.SnapshotJson).HasColumnType("jsonb");
        b.Property(x => x.Sha256).HasMaxLength(64);
        b.Property(x => x.AppendixSha256).HasMaxLength(64);
    }
}
