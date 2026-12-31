using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FarmMonitoring.Infrastructure.Persistence.Configurations;

public sealed class Mf01ScheduleEventConfiguration : IEntityTypeConfiguration<Mf01ScheduleEvent>
{
    public void Configure(EntityTypeBuilder<Mf01ScheduleEvent> b)
    {
        b.ToTable("mf01_schedule_events", t => t.HasCheckConstraint("ck_mf01_schedule_target",
            "\"Kind\" IN ('survey','installation','retrieval') AND \"ResourceId\" > 0 AND \"Revision\" >= 0"));
        b.Property(x => x.Kind).HasMaxLength(16);
        b.Property(x => x.Action).HasMaxLength(32);
        b.Property(x => x.Source).HasMaxLength(120);
        b.Property(x => x.ResumeStatus).HasMaxLength(48);
        b.Property(x => x.Note).HasMaxLength(1000);
        b.HasIndex(x => new { x.Kind, x.ResourceId, x.Id });
        b.HasIndex(x => new { x.Kind, x.ResourceId, x.Revision, x.Action, x.Source })
            .IsUnique().HasFilter("\"Source\" IS NOT NULL");
    }
}
