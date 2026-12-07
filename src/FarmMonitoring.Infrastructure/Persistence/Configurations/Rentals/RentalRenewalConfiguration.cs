using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FarmMonitoring.Infrastructure.Persistence.Configurations;

public sealed class RentalRenewalConfiguration :
    IEntityTypeConfiguration<RentalRenewal>, IEntityTypeConfiguration<RentalRenewalReminder>
{
    public void Configure(EntityTypeBuilder<RentalRenewal> b)
    {
        b.ToTable("rental_renewals", t =>
        {
            t.HasCheckConstraint("ck_rental_renewal_duration",
                """ "Months" BETWEEN 0 AND 120 AND "Days" BETWEEN 0 AND 366 AND ("Months" > 0 OR "Days" > 0) """);
            t.HasCheckConstraint("ck_rental_renewal_payment", """ "AmountVnd" > 0 """);
            t.HasCheckConstraint("ck_rental_renewal_completion",
                """ ("Status" <> 'Completed' AND "EffectiveFrom" IS NULL AND "EffectiveUntil" IS NULL) OR ("Status" = 'Completed' AND "EffectiveFrom" IS NOT NULL AND "EffectiveUntil" > "EffectiveFrom") """);
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(32);
        b.Property(x => x.QuoteJson).HasColumnType("jsonb");
        b.Property(x => x.QuoteHash).HasMaxLength(64);
        b.Property(x => x.AppendixHash).HasMaxLength(64);
        b.HasOne<ElectronicRental>().WithMany().HasForeignKey(x => x.ElectronicRentalId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.RentalZone).WithMany().HasForeignKey(x => x.RentalZoneId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.ReviewedById).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.ResolvedById).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.Status, x.DeadlineAt });
        b.HasIndex(x => new { x.RentalZoneId, x.EffectiveFrom });
        b.HasIndex(x => x.RentalZoneId).IsUnique().HasFilter(
            """ "Status" IN ('PendingAdminApproval','PendingOwnerConfirmation','PendingPayment','PaymentReconciliation') """);
    }

    public void Configure(EntityTypeBuilder<RentalRenewalReminder> b)
    {
        b.ToTable("rental_renewal_reminders");
        b.HasKey(x => new { x.RentalZoneId, x.EndsAt, x.RecipientId });
        b.HasOne<ElectronicRentalZone>().WithMany().HasForeignKey(x => x.RentalZoneId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.RecipientId).OnDelete(DeleteBehavior.Restrict);
    }
}
