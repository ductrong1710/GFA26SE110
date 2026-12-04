using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Domain.Entities;

namespace FarmMonitoring.Application.Interfaces;

public enum VisitAccess { Reader, Engineer, Administrator }

public interface ISiteVisitRepository
{
    Task MarkOverdueVisitsAsync(CancellationToken ct) => Task.CompletedTask;
    Task<IReadOnlyList<SiteVisitCalendarItem>> CalendarAsync(int engineerId, DateTimeOffset from, DateTimeOffset to,
        CancellationToken ct) => throw new NotSupportedException();
    Task<IReadOnlyList<SiteVisitOffice>> ListOfficesAsync(CancellationToken ct);
    Task<SiteVisitOffice> SaveOfficeAsync(int adminId, int? id, string name, string mapsUrl, SiteVisitCoordinates? coordinates, CancellationToken ct);

    // Mutations execute while holding the actor and consultation row locks.
    Task<T> WithVisitAsync<T>(int id, int actor, VisitAccess access, bool write,
        Func<Consultation, List<SiteVisitProposal>, bool, T> action, CancellationToken ct, Func<Task>? beforeMutation = null,
        Func<Consultation, List<SiteVisitProposal>, Task>? beforeChannelChange = null);
}
