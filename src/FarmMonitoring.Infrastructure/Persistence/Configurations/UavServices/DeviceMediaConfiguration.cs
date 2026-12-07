using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
namespace FarmMonitoring.Infrastructure.Persistence.Configurations;

public sealed class DeviceMediaConfiguration : IEntityTypeConfiguration<DeviceMediaUpload>,IEntityTypeConfiguration<DeviceMediaChunk>
{
    public void Configure(EntityTypeBuilder<DeviceMediaUpload> b)
    {
        b.ToTable("device_media_uploads"); b.HasKey(x=>x.Id);
        b.HasIndex(x=>new{x.GatewayId,x.MissionId,x.ClientMediaId}).IsUnique();
        b.HasIndex(x=>x.VideoId).IsUnique();
        b.Property(x=>x.ClientMediaId).HasMaxLength(160); b.Property(x=>x.Sha256).HasMaxLength(64);
        b.Property(x=>x.ManifestJson).HasColumnType("text");
        b.HasOne<Gateway>().WithMany().HasForeignKey(x=>x.GatewayId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Mission>().WithMany().HasForeignKey(x=>x.MissionId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<UavServiceRequest>().WithMany().HasForeignKey(x=>x.ServiceId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<UavServiceVideo>().WithMany().HasForeignKey(x=>x.VideoId).OnDelete(DeleteBehavior.Restrict);
        Columns(b);
    }
    public void Configure(EntityTypeBuilder<DeviceMediaChunk> b)
    {
        b.ToTable("device_media_chunks"); b.HasKey(x=>new{x.UploadId,x.Offset});
        b.Property(x=>x.Sha256).HasMaxLength(64);
        b.HasOne<DeviceMediaUpload>().WithMany().HasForeignKey(x=>x.UploadId).OnDelete(DeleteBehavior.Cascade);
        Columns(b);
    }
    private static void Columns<T>(EntityTypeBuilder<T> b) where T:class
    { foreach(var p in b.Metadata.GetProperties()) p.SetColumnName(System.Text.Json.JsonNamingPolicy.SnakeCaseLower.ConvertName(p.Name)); }
}
