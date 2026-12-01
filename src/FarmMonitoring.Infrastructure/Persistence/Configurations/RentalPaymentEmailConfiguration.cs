using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FarmMonitoring.Infrastructure.Persistence.Configurations;

public sealed class RentalPaymentEmailConfiguration : IEntityTypeConfiguration<RentalPaymentEmail>
{
    public void Configure(EntityTypeBuilder<RentalPaymentEmail> b)
    {
        b.ToTable("rental_payment_emails");
        b.Property(x => x.Status).HasMaxLength(16);
        b.Property(x => x.Recipient).HasMaxLength(254);
        b.Property(x => x.Error).HasMaxLength(255);
        b.HasOne<PayOsTransaction>().WithMany().HasForeignKey(x => x.PayOsTransactionId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.AdminId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.PayOsTransactionId, x.RequestId }).IsUnique();
    }
}