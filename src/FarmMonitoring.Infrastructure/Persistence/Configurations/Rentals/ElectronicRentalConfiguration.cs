using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FarmMonitoring.Infrastructure.Persistence.Configurations;

public sealed class ElectronicRentalConfiguration : IEntityTypeConfiguration<ElectronicRental>
{
    public void Configure(EntityTypeBuilder<ElectronicRental> b)
    {
        b.ToTable("electronic_rentals");
        b.Property(x => x.Id).HasColumnName("id");
        b.HasIndex(x => x.ProposalId).IsUnique();
        b.HasIndex(x => x.RequestId).IsUnique();
        b.HasIndex(x => x.RentalContractId).IsUnique();
        b.HasOne(x => x.Proposal).WithMany().HasForeignKey(x => x.ProposalId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Request).WithMany().HasForeignKey(x => x.RequestId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.RentalContract).WithMany().HasForeignKey(x => x.RentalContractId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<InstallationAcceptance>().WithMany().HasForeignKey(x => x.AcceptanceId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<PayOsTransaction>().WithMany().HasForeignKey(x => x.DepositTransactionId).OnDelete(DeleteBehavior.Restrict);
        b.Property(x => x.SnapshotJson).HasColumnType("jsonb");
        b.Property(x => x.TenantProfileJson).HasColumnType("jsonb");
        b.Property(x => x.CancellationJson).HasColumnType("jsonb");
        b.HasMany(x => x.Documents).WithOne().HasForeignKey(x => x.ElectronicRentalId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Zones).WithOne(x => x.Rental).HasForeignKey(x => x.ElectronicRentalId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.FarmSerials).WithOne(x => x.Rental).HasForeignKey(x => x.ElectronicRentalId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class RentalTermsVersionConfiguration : IEntityTypeConfiguration<RentalTermsVersion>
{
    public void Configure(EntityTypeBuilder<RentalTermsVersion> b)
    {
        b.ToTable("rental_terms_versions");
        b.Property(x => x.DepositPolicyVersionId).HasColumnName("deposit_policy_version_id");
        b.HasIndex(x => x.DepositPolicyVersionId);
        b.HasOne<RentalDepositPolicyVersion>().WithMany().HasForeignKey(x => x.DepositPolicyVersionId).OnDelete(DeleteBehavior.Restrict);
        b.Property(x => x.VideoPolicyVersion).HasDefaultValue(0);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.AuthorId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class RentalDocumentConfiguration : IEntityTypeConfiguration<RentalDocument>
{
    public void Configure(EntityTypeBuilder<RentalDocument> b)
    {
        b.ToTable("rental_documents");
        b.HasIndex(x => new { x.ElectronicRentalId, x.Version }).IsUnique();
        b.HasOne<RentalTermsVersion>().WithMany().HasForeignKey(x => x.TermsVersionId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.AcceptedById).OnDelete(DeleteBehavior.Restrict);
        b.Property(x => x.Sha256).HasMaxLength(64);
    }
}

public sealed class ElectronicRentalZoneConfiguration : IEntityTypeConfiguration<ElectronicRentalZone>
{
    public void Configure(EntityTypeBuilder<ElectronicRentalZone> b)
    {
        b.ToTable("electronic_rental_zones");
        b.HasIndex(x => new { x.ElectronicRentalId, x.ZoneId }).IsUnique();
        b.HasOne<Zone>().WithMany().HasForeignKey(x => x.ZoneId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<SurveyZone>().WithMany().HasForeignKey(x => x.SurveyZoneId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Serials).WithOne().HasForeignKey(x => x.RentalZoneId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class RentalInstalledSerialConfiguration : IEntityTypeConfiguration<RentalInstalledSerial>
{
    public void Configure(EntityTypeBuilder<RentalInstalledSerial> b)
    {
        b.ToTable("rental_installed_serials");
        b.HasIndex(x => x.SetupId).IsUnique();
        b.HasOne<RentalSupplement>().WithMany().HasForeignKey(x => x.RentalSupplementId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Setup).WithMany().HasForeignKey(x => x.SetupId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class ElectronicRentalFarmSerialConfiguration : IEntityTypeConfiguration<ElectronicRentalFarmSerial>
{
    public void Configure(EntityTypeBuilder<ElectronicRentalFarmSerial> b)
    {
        b.ToTable("electronic_rental_farm_serials");
        b.HasIndex(x => x.SetupId).IsUnique();
        b.HasOne(x => x.Rental).WithMany(x => x.FarmSerials).HasForeignKey(x => x.ElectronicRentalId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Setup).WithMany().HasForeignKey(x => x.SetupId).OnDelete(DeleteBehavior.Restrict);
    }
}
