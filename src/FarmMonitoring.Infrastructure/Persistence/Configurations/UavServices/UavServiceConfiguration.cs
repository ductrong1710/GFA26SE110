using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
namespace FarmMonitoring.Infrastructure.Persistence.Configurations;

public sealed class UavServiceConfiguration : IEntityTypeConfiguration<UavServiceRequest>, IEntityTypeConfiguration<UavServiceQuote>,
    IEntityTypeConfiguration<UavServicePayment>, IEntityTypeConfiguration<UavServiceVideo>, IEntityTypeConfiguration<UavServiceHistory>
{
    public void Configure(EntityTypeBuilder<UavServiceRequest> b)
    {
        b.ToTable("uav_service_requests"); b.HasKey(x=>x.Id);
        b.Property(x=>x.Type).HasMaxLength(16); b.Property(x=>x.Status).HasMaxLength(32);
        b.Property(x=>x.FlightStatus).HasMaxLength(32); b.Property(x=>x.UploadStatus).HasMaxLength(32); b.Property(x=>x.AcceptanceStatus).HasMaxLength(32);
        b.Property(x=>x.Notes).HasMaxLength(2000); b.Property(x=>x.FlightNote).HasMaxLength(2000);
        b.Property(x=>x.AcceptanceReason).HasMaxLength(2000); b.Property(x=>x.CoverageReason).HasMaxLength(1000);
        b.HasOne<Farm>().WithMany().HasForeignKey(x=>x.FarmId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Zone>().WithMany().HasForeignKey(x=>x.ZoneId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x=>x.RequestedById).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x=>x.OperatorId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x=>x.ScheduledById).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Mission>().WithMany().HasForeignKey(x=>x.MissionId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x=>x.MissionId).IsUnique();
        b.HasOne<Uav>().WithMany().HasForeignKey(x=>x.UavId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Gateway>().WithMany().HasForeignKey(x=>x.GatewayId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<RentalContract>().WithMany().HasForeignKey(x=>x.CoveredContractId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x=>new{x.StartAt,x.EndAt});
        Columns(b);
    }
    public void Configure(EntityTypeBuilder<UavServiceQuote> b)
    {
        b.ToTable("uav_service_quotes"); b.HasKey(x=>x.Id); b.HasIndex(x=>new{x.RequestId,x.Version}).IsUnique();
        b.HasOne<UavServiceRequest>().WithMany(x=>x.Quotes).HasForeignKey(x=>x.RequestId).OnDelete(DeleteBehavior.Restrict);
        b.Property(x=>x.Scope).HasMaxLength(2000); b.Property(x=>x.LinesJson).HasColumnType("jsonb");
        b.HasOne<User>().WithMany().HasForeignKey(x=>x.CreatedById).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x=>x.AcceptedById).OnDelete(DeleteBehavior.Restrict);
        Columns(b);
    }
    public void Configure(EntityTypeBuilder<UavServicePayment> b)
    {
        b.ToTable("uav_service_payments"); b.HasKey(x=>x.QuoteId);
        b.HasOne<UavServiceQuote>().WithOne(x=>x.Payment).HasForeignKey<UavServicePayment>(x=>x.QuoteId).OnDelete(DeleteBehavior.Restrict);
        b.Property(x=>x.Reference).HasMaxLength(200); b.Property(x=>x.EvidenceJson).HasColumnType("jsonb");
        b.HasOne<User>().WithMany().HasForeignKey(x=>x.VerifiedById).OnDelete(DeleteBehavior.Restrict);
        Columns(b);
    }
    public void Configure(EntityTypeBuilder<UavServiceVideo> b)
    {
        b.ToTable("uav_service_videos"); b.HasKey(x=>x.Id); b.HasIndex(x=>x.StorageKey).IsUnique();
        b.Property(x=>x.StorageKey).HasMaxLength(64); b.Property(x=>x.Name).HasMaxLength(200);
        b.HasOne<UavServiceRequest>().WithMany(x=>x.Videos).HasForeignKey(x=>x.RequestId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x=>x.UploadedById).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Gateway>().WithMany().HasForeignKey(x=>x.UploadedByGatewayId).OnDelete(DeleteBehavior.Restrict);
        b.ToTable("uav_service_videos",t=>t.HasCheckConstraint("ck_video_upload_actor","(uploaded_by_id IS NOT NULL) <> (uploaded_by_gateway_id IS NOT NULL)"));
        Columns(b);
    }
    public void Configure(EntityTypeBuilder<UavServiceHistory> b)
    {
        b.ToTable("uav_service_history"); b.HasKey(x=>x.Id);
        b.HasOne<UavServiceRequest>().WithMany(x=>x.History).HasForeignKey(x=>x.RequestId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x=>x.ActorId).OnDelete(DeleteBehavior.Restrict);
        b.Property(x=>x.Action).HasMaxLength(32); b.Property(x=>x.Note).HasMaxLength(2000);
        Columns(b);
    }
    private static void Columns<T>(EntityTypeBuilder<T> builder) where T : class
    {
        foreach (var property in builder.Metadata.GetProperties())
            property.SetColumnName(System.Text.Json.JsonNamingPolicy.SnakeCaseLower.ConvertName(property.Name));
    }
}
