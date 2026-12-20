using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FarmMonitoring.Infrastructure.Persistence.Configurations;

public sealed class GatewayPairingConfiguration : IEntityTypeConfiguration<GatewayPairing>
{
    public void Configure(EntityTypeBuilder<GatewayPairing> b)
    {
        b.ToTable("gateway_pairings");
        b.HasOne<GatewayCredential>().WithMany().HasForeignKey(x => x.PreviousCredentialId).OnDelete(DeleteBehavior.Restrict);
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.HasOne<Gateway>().WithMany().HasForeignKey(x => x.GatewayId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<GatewayCredential>().WithMany().HasForeignKey(x => x.CredentialId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.GatewayId).IsUnique().HasFilter("\"ClosedAt\" IS NULL");
        b.Property(x => x.BoardSerial).HasMaxLength(16);
        b.Property(x => x.ProofHash).HasMaxLength(64);
        b.Property(x => x.InvitationHash).HasMaxLength(64);
    }
}
