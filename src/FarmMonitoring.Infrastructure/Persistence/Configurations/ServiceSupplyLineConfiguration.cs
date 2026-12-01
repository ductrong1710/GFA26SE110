using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FarmMonitoring.Infrastructure.Persistence.Configurations;
public sealed class ServiceSupplyLineConfiguration : IEntityTypeConfiguration<ServiceSupplyLine>
{
    public void Configure(EntityTypeBuilder<ServiceSupplyLine> b)
    {
        b.ToTable("service_supply_lines", t =>
        {
            t.HasCheckConstraint("ck_service_supply_lines", "requested > 0 AND approved >= 0 AND received >= 0 AND used >= 0 AND used <= received AND received <= approved AND approved <= requested");
            // Line zero identifies the serialized replacement; material quote lines start at one.
            t.HasCheckConstraint("ck_service_supply_line_number", "plan_line_number >= 0");
        }); b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id").UseIdentityByDefaultColumn();
        b.Property(x => x.RequestId).HasColumnName("request_id");
        b.Property(x => x.PlanLineNumber).HasColumnName("plan_line_number");
        b.Property(x => x.Name).HasColumnName("name").HasMaxLength(200);
        b.Property(x => x.Requested).HasColumnName("requested");
        b.Property(x => x.Approved).HasColumnName("approved");
        b.Property(x => x.Received).HasColumnName("received");
        b.Property(x => x.Used).HasColumnName("used");
        b.HasOne<ServiceSupplyRequest>().WithMany(x => x.Lines).HasForeignKey(x => x.RequestId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.RequestId, x.PlanLineNumber }).IsUnique();
    }
}
