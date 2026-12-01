using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FarmMonitoring.Infrastructure.Persistence.Configurations;

public sealed class TravelFeePolicyConfiguration : IEntityTypeConfiguration<TravelFeePolicyVersion>
{
    public void Configure(EntityTypeBuilder<TravelFeePolicyVersion> builder)
    {
        builder.ToTable("travel_fee_policy_versions", table =>
        {
            table.HasCheckConstraint("ck_travel_fee_thresholds",
                "free_below_km > 0 AND first_tier_through_km > free_below_km AND base_through_km > first_tier_through_km");
            table.HasCheckConstraint("ck_travel_fee_amounts",
                "first_tier_vnd >= 0 AND base_vnd >= first_tier_vnd AND extra_vnd_per_km >= 0");
        });
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(x => x.FreeBelowKm).HasColumnName("free_below_km").HasPrecision(12, 3);
        builder.Property(x => x.FirstTierThroughKm).HasColumnName("first_tier_through_km").HasPrecision(12, 3);
        builder.Property(x => x.BaseThroughKm).HasColumnName("base_through_km").HasPrecision(12, 3);
        builder.Property(x => x.FirstTierVnd).HasColumnName("first_tier_vnd");
        builder.Property(x => x.BaseVnd).HasColumnName("base_vnd");
        builder.Property(x => x.ExtraVndPerKm).HasColumnName("extra_vnd_per_km");
        builder.Property(x => x.EffectiveFrom).HasColumnName("effective_from");
        builder.Property(x => x.CreatedBy).HasColumnName("created_by");
        builder.Property(x => x.ChangeReason).HasColumnName("change_reason").HasMaxLength(500);
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedBy).OnDelete(DeleteBehavior.Restrict);
    }
}
