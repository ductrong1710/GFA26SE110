using FarmMonitoring.Domain.Entities;

namespace FarmMonitoring.UnitTests;

public sealed class RentalRetrievalRulesTests
{
    [Fact]
    public void Field_window_starts_at_the_correct_milestone_and_excludes_the_end()
    {
        var start = new DateTimeOffset(2026, 12, 7, 1, 0, 0, TimeSpan.Zero);
        var work = new RentalZoneRetrieval { TripStartAt = start, AppointmentAt = start.AddHours(1), TripEndAt = start.AddHours(3) };
        Assert.False(work.InFieldWindow(start.AddSeconds(-1), departing: true));
        Assert.True(work.InFieldWindow(start, departing: true));
        Assert.False(work.InFieldWindow(start, departing: false));
        Assert.True(work.InFieldWindow(work.AppointmentAt, departing: false));
        Assert.False(work.InFieldWindow(work.TripEndAt, departing: false));
    }

    [Fact]
    public void Inspection_requires_physical_receipt_and_damaged_serials_go_to_repair()
    {
        var now = new DateTimeOffset(2026, 12, 7, 1, 0, 0, TimeSpan.Zero);
        var item = new RentalRetrievalItem();
        Assert.False(item.CanInspect(RentalRetrievalInspection.Available));
        item.Outcome = RentalRetrievalOutcome.Damaged;
        item.RemovedAt = now;
        Assert.False(item.CanInspect(RentalRetrievalInspection.WaitingRepair));
        item.ReceivedAt = now.AddHours(1);
        Assert.False(item.CanInspect(RentalRetrievalInspection.Available));
        Assert.True(item.CanInspect(RentalRetrievalInspection.WaitingRepair));
        item.Outcome = RentalRetrievalOutcome.Removed;
        Assert.True(item.CanInspect(RentalRetrievalInspection.Available));
        item.InspectedAt = now.AddHours(2);
        Assert.False(item.CanInspect(RentalRetrievalInspection.Available));
    }
}
