using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FarmMonitoring.Infrastructure.Persistence.Configurations;

public sealed class OnlineConsultationReportConfiguration : IEntityTypeConfiguration<OnlineConsultationReport>
{
    public void Configure(EntityTypeBuilder<OnlineConsultationReport> b)
    {
        b.ToTable("online_consultation_reports");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.ConsultationId).HasColumnName("consultation_id");
        b.Property(x => x.EngineerId).HasColumnName("engineer_id");
        b.Property(x => x.Revision).HasColumnName("revision");
        b.Property(x => x.Version).HasColumnName("version");
        b.Property(x => x.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.ContentJson).HasColumnName("content_json").HasColumnType("jsonb");
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.SubmittedAt).HasColumnName("submitted_at");
        b.Property(x => x.ReviewerId).HasColumnName("reviewer_id");
        b.Property(x => x.ReviewedAt).HasColumnName("reviewed_at");
        b.Property(x => x.ReviewNote).HasColumnName("review_note").HasMaxLength(2000);
        b.HasIndex(x => new { x.ConsultationId, x.Revision }).IsUnique();
        b.HasIndex(x => new { x.Status, x.SubmittedAt });
        b.HasOne<Consultation>().WithMany().HasForeignKey(x => x.ConsultationId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.EngineerId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.ReviewerId).OnDelete(DeleteBehavior.Restrict);
    }
}
