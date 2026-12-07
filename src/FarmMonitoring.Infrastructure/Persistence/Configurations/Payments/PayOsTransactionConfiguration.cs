using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FarmMonitoring.Infrastructure.Persistence.Configurations;

public sealed class PayOsTransactionConfiguration : IEntityTypeConfiguration<PayOsTransaction>
{
    public void Configure(EntityTypeBuilder<PayOsTransaction> b)
    {
        b.ToTable("payos_transactions", table => table.HasCheckConstraint("ck_payos_transaction_type_target", """
            ("RentalRenewalId" IS NULL AND (("CropConversionId" IS NULL AND "CropConversionResultHash" IS NULL AND
            ((("ZoneExpansionQuoteId" IS NULL) AND ((num_nonnulls("RentalSupplementQuoteId","RentalSupplementFinalQuoteId") = 0 AND (
              ("PaymentType" = 'SITE_VISIT' AND "ProposalId" IS NOT NULL AND "RentalProposalId" IS NULL AND "RentalStockHoldId" IS NULL AND "ElectronicRentalId" IS NULL)
              OR ("PaymentType" = 'RENTAL_DEPOSIT' AND "ProposalId" IS NULL AND "RentalProposalId" IS NOT NULL AND "RentalStockHoldId" IS NOT NULL AND "ElectronicRentalId" IS NULL)
              OR ("PaymentType" = 'RENTAL_BALANCE' AND "ProposalId" IS NULL AND "RentalProposalId" IS NULL AND "RentalStockHoldId" IS NULL AND "ElectronicRentalId" IS NOT NULL)
            )) OR (num_nonnulls("ProposalId","RentalProposalId","RentalStockHoldId","ElectronicRentalId") = 0 AND (
              ("PaymentType" = 'SUPPLEMENT_SERVICE' AND "RentalSupplementQuoteId" IS NOT NULL AND "RentalSupplementFinalQuoteId" IS NULL)
              OR ("PaymentType" = 'SUPPLEMENT_RENT' AND "RentalSupplementQuoteId" IS NULL AND "RentalSupplementFinalQuoteId" IS NOT NULL)
            )))) OR ("PaymentType" = 'ZONE_EXPANSION_RENT' AND "ZoneExpansionQuoteId" IS NOT NULL AND
                num_nonnulls("ProposalId","RentalProposalId","RentalStockHoldId","ElectronicRentalId","RentalSupplementQuoteId","RentalSupplementFinalQuoteId") = 0)))
            OR ("PaymentType" = 'CROP_CONVERSION' AND "CropConversionId" IS NOT NULL AND "CropConversionResultHash" IS NOT NULL AND
                "AmountVnd" > 0 AND num_nonnulls("ProposalId","RentalProposalId","RentalStockHoldId","ElectronicRentalId","RentalSupplementQuoteId","RentalSupplementFinalQuoteId","ZoneExpansionQuoteId") = 0)))
            OR ("PaymentType" = 'RENTAL_RENEWAL' AND "RentalRenewalId" IS NOT NULL AND "AmountVnd" > 0 AND
                num_nonnulls("ProposalId","RentalProposalId","RentalStockHoldId","ElectronicRentalId","RentalSupplementQuoteId","RentalSupplementFinalQuoteId","ZoneExpansionQuoteId","CropConversionId","CropConversionResultHash") = 0)
            """));
        b.HasKey(x => x.Id);
        b.HasIndex(x => x.RentalRenewalId).IsUnique();
        b.HasOne<RentalRenewal>().WithMany().HasForeignKey(x => x.RentalRenewalId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.CropConversionId).IsUnique().HasFilter("""
            "CropConversionId" IS NOT NULL AND "Status" IN ('CREATING','PENDING','RECONCILIATION_REQUIRED','SUCCEEDED')
            """);
        b.HasOne<CropConversion>().WithMany().HasForeignKey(x => x.CropConversionId).OnDelete(DeleteBehavior.Restrict);
        b.Property(x => x.CropConversionResultHash).HasMaxLength(64);
        b.HasIndex(x => x.ZoneExpansionQuoteId).IsUnique().HasFilter("""
            "Status" IN ('CREATING','PENDING','RECONCILIATION_REQUIRED','SUCCEEDED')
            """);
        b.HasOne<RentalZoneExpansionQuote>().WithMany().HasForeignKey(x => x.ZoneExpansionQuoteId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.OrderCode).IsUnique();
        b.HasIndex(x => x.PublicStatusToken).IsUnique().HasFilter("\"PublicStatusToken\" IS NOT NULL");
        b.HasIndex(x => x.PaymentLinkId).IsUnique().HasFilter("\"PaymentLinkId\" IS NOT NULL");
        b.HasIndex(x => x.ProposalId);
        b.HasIndex(x => new { x.ProposalId, x.Status });
        b.HasIndex(x => new { x.RentalProposalId, x.Status });
        b.HasIndex(x => x.RentalProposalId).IsUnique().HasFilter("\"PaymentType\" = 'RENTAL_DEPOSIT' AND \"Status\" IN ('CREATING', 'PENDING', 'RECONCILIATION_REQUIRED')");
        b.HasIndex(x => x.ElectronicRentalId).IsUnique().HasFilter("\"PaymentType\" = 'RENTAL_BALANCE' AND \"Status\" IN ('CREATING', 'PENDING', 'RECONCILIATION_REQUIRED', 'SUCCEEDED')");
        b.HasOne(x => x.ElectronicRental).WithMany().HasForeignKey(x => x.ElectronicRentalId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.RentalSupplementQuoteId).IsUnique().HasFilter("""
            "Status" IN ('CREATING','PENDING','RECONCILIATION_REQUIRED','SUCCEEDED')
            """);
        b.HasOne<RentalSupplementQuote>().WithMany().HasForeignKey(x => x.RentalSupplementQuoteId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.RentalSupplementFinalQuoteId).IsUnique().HasFilter("""
            "Status" IN ('CREATING','PENDING','RECONCILIATION_REQUIRED','SUCCEEDED')
            """);
        b.HasOne<RentalSupplementFinalQuote>().WithMany().HasForeignKey(x => x.RentalSupplementFinalQuoteId).OnDelete(DeleteBehavior.Restrict);
        b.Property(x => x.PaymentType).HasMaxLength(24).HasDefaultValue("SITE_VISIT").IsRequired();
        b.Property(x => x.Status).HasMaxLength(32);
        b.Property(x => x.CheckoutUrl).HasMaxLength(2048);
        b.Property(x => x.QrCode).HasMaxLength(4096);
        b.Property(x => x.ProviderReference).HasMaxLength(128);
        b.Property(x => x.ProviderPaymentLinkId).HasMaxLength(128);
        b.Property(x => x.ProviderCode).HasMaxLength(32);
        b.Property(x => x.ProviderTransactionDateTime).HasMaxLength(64);
        b.HasOne(x => x.Proposal).WithMany(x => x.PayOsTransactions).HasForeignKey(x => x.ProposalId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.RentalProposal).WithMany().HasForeignKey(x => x.RentalProposalId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<RentalStockHold>().WithMany().HasForeignKey(x => x.RentalStockHoldId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedBy).OnDelete(DeleteBehavior.Restrict);
    }
}
