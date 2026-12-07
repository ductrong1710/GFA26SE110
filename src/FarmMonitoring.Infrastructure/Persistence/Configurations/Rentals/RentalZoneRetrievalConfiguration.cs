using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FarmMonitoring.Infrastructure.Persistence.Configurations;

public sealed class RentalZoneRetrievalConfiguration : IEntityTypeConfiguration<RentalZoneRetrieval>
{
    public void Configure(EntityTypeBuilder<RentalZoneRetrieval> b)
    {
        b.ToTable("rental_zone_retrievals", t => t.HasCheckConstraint("ck_retrieval_schedule",
            "\"TripStartAt\" <= \"AppointmentAt\" AND \"AppointmentAt\" < \"TripEndAt\""));
        b.HasOne<ElectronicRental>().WithMany().HasForeignKey(x => x.RentalId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Farm>().WithMany().HasForeignKey(x => x.FarmId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Trip).WithMany().HasForeignKey(x => x.ActiveTripId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.RentalId, x.Status });
        b.HasIndex(x => new { x.Status, x.AppointmentAt });
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(32);
        b.Property(x => x.Revision).IsConcurrencyToken();
        b.Property(x => x.FollowUp).HasMaxLength(2000);
        b.HasMany(x => x.Items).WithOne().HasForeignKey(x => x.RetrievalId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.History).WithOne().HasForeignKey(x => x.RetrievalId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class RentalRetrievalItemConfiguration : IEntityTypeConfiguration<RentalRetrievalItem>
{
    public void Configure(EntityTypeBuilder<RentalRetrievalItem> b)
    {
        b.ToTable("rental_retrieval_items");
        b.HasOne(x => x.Setup).WithMany().HasForeignKey(x => x.SetupId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Zone>().WithMany().HasForeignKey(x => x.ZoneId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.StockMovement).WithMany().HasForeignKey(x => x.StockMovementId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.StockMovementId).IsUnique();
        b.HasIndex(x => new { x.RetrievalId, x.SetupId }).IsUnique();
        b.HasIndex(x => x.SetupId).IsUnique().HasFilter("\"Open\"");
        b.Property(x => x.Outcome).HasConversion<string>().HasMaxLength(16);
        b.Property(x => x.Inspection).HasConversion<string>().HasMaxLength(16);
        b.Property(x => x.Note).HasMaxLength(2000);
        b.Property(x => x.ImagesJson).HasColumnType("jsonb");
    }
}

public sealed class RentalRetrievalEventConfiguration : IEntityTypeConfiguration<RentalRetrievalEvent>
{
    public void Configure(EntityTypeBuilder<RentalRetrievalEvent> b)
    {
        b.ToTable("rental_retrieval_events");
        b.HasOne<User>().WithMany().HasForeignKey(x => x.ActorId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.RetrievalId, x.Revision }).IsUnique();
        b.Property(x => x.Action).HasMaxLength(40);
        b.Property(x => x.PayloadJson).HasColumnType("jsonb");
    }
}
