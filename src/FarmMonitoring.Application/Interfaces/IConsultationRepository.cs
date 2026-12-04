using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Domain.Entities;

namespace FarmMonitoring.Application.Interfaces;

public interface IConsultationRepository
{
    Task<string?> OrdinaryAssignmentBlockAsync(Consultation row, CancellationToken ct);
    Task<bool> IsEngineerTaskCompletedAsync(int id, CancellationToken ct);
    Task CreateAsync(Consultation consultation, CancellationToken ct);
    IAsyncEnumerable<string> OwnerContactPhones(int ownerId);
    Task<PagedResult<OwnerConsultation>> OwnerConsultationsAsync(int ownerId, PageQuery query, CancellationToken ct);
    Task<OwnerConsultation?> OwnerConsultationAsync(int ownerId, int id, CancellationToken ct);
    Task<PagedResult<ConsultationSummary>> ListAsync(int engineerId, bool administrator, ConsultationQuery query, CancellationToken ct);
    Task BindCustomerAsync(int id, int administratorId, CustomerFarmRequest request, DateTimeOffset now, CancellationToken ct);
    Task<PagedResult<ConsultationSummary>> FarmConsultationsAsync(int farmId, int userId, bool administrator, PageQuery query, CancellationToken ct);
    Task<RentalAdjustmentView?> GetRentalAdjustmentAsync(int id, CancellationToken ct) => Task.FromResult<RentalAdjustmentView?>(null);
    Task<int?> GetZoneExpansionIdAsync(int id, CancellationToken ct) => Task.FromResult<int?>(null);
    Task<int?> GetCropConversionIdAsync(int id, CancellationToken ct) => Task.FromResult<int?>(null);
    Task<Consultation?> GetAsync(int id, CancellationToken ct);
    Task<Dictionary<int, string>> GetParticipantNamesAsync(int[] ids, CancellationToken ct);
    Task<IReadOnlyList<ConsultationAssignmentCandidate>> ListAssignmentCandidatesAsync(int id, CancellationToken ct);
    Task<string?> AssignmentRequestBlockAsync(Consultation row, bool engineerTaskCompleted, bool cancelConsultation, CancellationToken ct);
    Task RequestReturnAsync(int id, int engineerId, string reason, bool cancelConsultation, DateTimeOffset now, CancellationToken ct);
    Task ReviewReturnAsync(int id, int adminId, ConsultationReturnDecision decision, DateTimeOffset now, CancellationToken ct);
    Task AssignAsync(int id, int administratorId, AssignConsultationRequest request, CancellationToken ct);
    Task RespondToAssignmentAsync(int id, int engineerId, RespondToConsultationAssignment request, CancellationToken ct);
    Task ExpireAssignmentsAsync(CancellationToken ct);
    Task FollowUpAsync(int id, int engineerId, FollowUpRequest request, DateTimeOffset now, CancellationToken ct);
    Task AddSurveyAsync(FarmSurvey survey, int expectedRevision, CancellationToken ct);
    Task<PagedResult<SurveySummary>> ListSurveysAsync(int consultationId, PageQuery query, CancellationToken ct);
    Task<FarmSurvey?> GetSurveyAsync(int consultationId, int surveyId, CancellationToken ct);
}
