using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FarmMonitoring.Infrastructure.Persistence.Configurations;

public sealed class RentalAdjustmentConfiguration : IEntityTypeConfiguration<RentalAdjustment>
{
    public void Configure(EntityTypeBuilder<RentalAdjustment> b)
    {
        b.ToTable("rental_adjustments");
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(30);
        b.Property(x => x.Reason).HasMaxLength(1000);
        b.HasOne<Consultation>().WithMany().HasForeignKey(x => x.ConsultationId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<DeviceProposal>().WithMany().HasForeignKey(x => x.SourceProposalId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<OnlineConsultationReport>().WithMany().HasForeignKey(x => x.SourceReportId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<OnlineConsultationReport>().WithMany().HasForeignKey(x => x.DraftReportId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.RequestedBy).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.ConsultationId).IsUnique().HasFilter("\"Status\" <> 'COMPLETED'");
    }
}