using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FarmMonitoring.Infrastructure.Persistence.Configurations;

public sealed class CropFlexPolicyConfiguration : IEntityTypeConfiguration<CropFlexPolicyVersion>
{
    public void Configure(EntityTypeBuilder<CropFlexPolicyVersion> builder)
    {
        builder.ToTable("crop_flex_policy_versions", table => table.HasCheckConstraint("ck_crop_flex_terms", """
            basic_package_rate_bps BETWEEN 1 AND 10000
            AND basic_support_rate_bps BETWEEN 1 AND 10000
            AND basic_support_multiplier > 0
            AND standard_package_rate_bps BETWEEN 1 AND 10000
            AND standard_support_rate_bps BETWEEN 1 AND 10000
            AND standard_support_multiplier > 0
            AND premium_package_rate_bps BETWEEN 1 AND 10000
            AND premium_support_rate_bps BETWEEN 1 AND 10000
            AND premium_support_multiplier > 0
            AND basic_package_rate_bps < standard_package_rate_bps
            AND standard_package_rate_bps < premium_package_rate_bps
            AND basic_support_rate_bps < standard_support_rate_bps
            AND standard_support_rate_bps < premium_support_rate_bps
            AND basic_support_multiplier <= standard_support_multiplier
            AND standard_support_multiplier <= premium_support_multiplier
            """));
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(x => x.VersionCode).HasColumnName("version_code").HasMaxLength(32);
        builder.HasIndex(x => x.VersionCode).IsUnique();
        builder.Property(x => x.BasicPackageRateBps).HasColumnName("basic_package_rate_bps");
        builder.Property(x => x.BasicSupportRateBps).HasColumnName("basic_support_rate_bps");
        builder.Property(x => x.BasicSupportMultiplier).HasColumnName("basic_support_multiplier");
        builder.Property(x => x.StandardPackageRateBps).HasColumnName("standard_package_rate_bps");
        builder.Property(x => x.StandardSupportRateBps).HasColumnName("standard_support_rate_bps");
        builder.Property(x => x.StandardSupportMultiplier).HasColumnName("standard_support_multiplier");
        builder.Property(x => x.PremiumPackageRateBps).HasColumnName("premium_package_rate_bps");
        builder.Property(x => x.PremiumSupportRateBps).HasColumnName("premium_support_rate_bps");
        builder.Property(x => x.PremiumSupportMultiplier).HasColumnName("premium_support_multiplier");
        builder.Property(x => x.EffectiveAt).HasColumnName("effective_at");
        builder.Property(x => x.CreatedAt).HasColumnName("created_at");
        builder.Property(x => x.CreatedByUserId).HasColumnName("created_by_user_id");
        builder.Property(x => x.ChangeReason).HasColumnName("change_reason").HasMaxLength(500);
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}
