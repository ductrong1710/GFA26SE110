using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FarmMonitoring.Infrastructure.Persistence.Configurations;

internal sealed class RentalDepositConfiguration : IEntityTypeConfiguration<RentalDepositPolicyVersion>, IEntityTypeConfiguration<RentalDeposit>
{
    public void Configure(EntityTypeBuilder<RentalDepositPolicyVersion> builder)
    {
        builder.ToTable("rental_deposit_policy_versions", table =>
            table.HasCheckConstraint("ck_rental_deposit_policy_rate", "rate_bps BETWEEN 1 AND 10000"));
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(x => x.RateBps).HasColumnName("rate_bps");
        builder.Property(x => x.EffectiveAt).HasColumnName("effective_at");
        builder.Property(x => x.CreatedByUserId).HasColumnName("created_by_user_id");
        builder.Property(x => x.ChangeReason).HasColumnName("change_reason").HasMaxLength(500);
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedByUserId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<RentalDeposit> builder)
    {
        builder.ToTable("rental_deposits", table => table.HasCheckConstraint("ck_rental_deposit_amounts", """
            rate_bps BETWEEN 1 AND 10000 AND rental_vnd >= 0 AND crop_flex_fee_vnd >= 0
            AND deposit_vnd BETWEEN 0 AND rental_vnd
            AND initial_payment_vnd = deposit_vnd + crop_flex_fee_vnd
            AND remaining_vnd = rental_vnd - deposit_vnd
            """));
        builder.HasKey(x => x.HoldId);
        builder.Property(x => x.HoldId).HasColumnName("hold_id");
        builder.Property(x => x.PolicyVersionId).HasColumnName("policy_version_id");
        builder.Property(x => x.TermsVersionId).HasColumnName("terms_version_id");
        builder.HasIndex(x => x.TermsVersionId);
        builder.HasOne<RentalTermsVersion>().WithMany().HasForeignKey(x => x.TermsVersionId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(x => x.RateBps).HasColumnName("rate_bps");
        builder.Property(x => x.RentalVnd).HasColumnName("rental_vnd");
        builder.Property(x => x.CropFlexFeeVnd).HasColumnName("crop_flex_fee_vnd");
        builder.Property(x => x.DepositVnd).HasColumnName("deposit_vnd");
        builder.Property(x => x.InitialPaymentVnd).HasColumnName("initial_payment_vnd");
        builder.Property(x => x.RemainingVnd).HasColumnName("remaining_vnd");
        builder.Property(x => x.CreatedAt).HasColumnName("created_at");
        builder.HasOne(x => x.Hold).WithOne().HasForeignKey<RentalDeposit>(x => x.HoldId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<RentalDepositPolicyVersion>().WithMany().HasForeignKey(x => x.PolicyVersionId).OnDelete(DeleteBehavior.Restrict);
    }
}
