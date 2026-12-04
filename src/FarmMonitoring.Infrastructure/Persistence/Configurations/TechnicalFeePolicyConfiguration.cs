using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FarmMonitoring.Infrastructure.Persistence.Configurations;

public sealed class TechnicalFeePolicyConfiguration : IEntityTypeConfiguration<TechnicalFeePolicyVersion>
{
    public void Configure(EntityTypeBuilder<TechnicalFeePolicyVersion> builder)
    {
        builder.ToTable("technical_fee_policy_versions", table => table.HasCheckConstraint("ck_technical_fee_amounts",
            "removal_unit_price_vnd BETWEEN 0 AND 9007199254740991 AND installation_unit_price_vnd BETWEEN 0 AND 9007199254740991 " +
            "AND relocation_unit_price_vnd BETWEEN 0 AND 9007199254740991 AND configuration_unit_price_vnd BETWEEN 0 AND 9007199254740991"));
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(x => x.VersionCode).HasColumnName("version_code").HasMaxLength(32);
        builder.HasIndex(x => x.VersionCode).IsUnique();
        builder.Property(x => x.RemovalUnitPriceVnd).HasColumnName("removal_unit_price_vnd");
        builder.Property(x => x.InstallationUnitPriceVnd).HasColumnName("installation_unit_price_vnd");
        builder.Property(x => x.RelocationUnitPriceVnd).HasColumnName("relocation_unit_price_vnd");
        builder.Property(x => x.ConfigurationUnitPriceVnd).HasColumnName("configuration_unit_price_vnd");
        builder.Property(x => x.EffectiveAt).HasColumnName("effective_at");
        builder.Property(x => x.CreatedAt).HasColumnName("created_at");
        builder.Property(x => x.CreatedByUserId).HasColumnName("created_by_user_id");
        builder.Property(x => x.ChangeReason).HasColumnName("change_reason").HasMaxLength(500);
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}
