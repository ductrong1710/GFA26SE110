using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FarmMonitoring.Infrastructure.Persistence.Configurations;

public sealed class PiDiscoveryConfiguration : IEntityTypeConfiguration<PiDiscovery>
{
    public void Configure(EntityTypeBuilder<PiDiscovery> b)
    {
        b.ToTable("pi_discoveries");
        b.HasOne<GatewayCredential>().WithMany().HasForeignKey(x => x.PreviousCredentialId).OnDelete(DeleteBehavior.Restrict);
        b.HasKey(x => x.Fingerprint);
        b.Property(x => x.Fingerprint).HasMaxLength(64);
        b.Property(x => x.Challenge).HasMaxLength(64);
        b.Property(x => x.ProofHash).HasMaxLength(64);
        b.Property(x => x.Model).HasMaxLength(96);
        b.Property(x => x.BoardSerial).HasMaxLength(16);
        b.Property(x => x.Pattern).HasMaxLength(4);
        b.HasIndex(x => x.SeenAt);
        b.HasOne(x => x.Pairing).WithMany().HasForeignKey(x => x.PairingId).OnDelete(DeleteBehavior.Restrict);
    }
}
