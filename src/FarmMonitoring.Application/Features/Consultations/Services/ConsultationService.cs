using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using FluentValidation;
using System.Text.RegularExpressions;

namespace FarmMonitoring.Application.Features.Consultations;

public sealed class ConsultationService(IConsultationRepository repository, ICurrentUser current,
    IAuthRepository users, TimeProvider clock, IValidator<SubmitConsultationRequest> submitValidator,
    IValidator<FollowUpRequest> followUpValidator, IValidator<PageQuery> pageValidator, IValidator<SurveyRequest> surveyValidator,
    IFarmAccessRepository farms)
{
    public async Task<ConsultationReceipt> SubmitAsync(SubmitConsultationRequest request, CancellationToken ct)
    {
        await submitValidator.ValidateAndThrowAsync(request, ct);
        return await SaveSubmissionAsync(request, null, ct);
    }

    public async Task<ConsultationReceipt> SubmitNewGardenAsync(SubmitNewGardenConsultationRequest request, CancellationToken ct)
    {
        var owner = await RequireOwnerAsync(ct);
        var submission = new SubmitConsultationRequest(owner.FullName, request.Phone ?? "", owner.Email, request.FarmLocation,
            request.FarmArea, request.ServiceNeed, request.Content, request.CropType, request.PreferredChannel);
        await submitValidator.ValidateAndThrowAsync(submission, ct);
        return await SaveSubmissionAsync(submission, owner.Id, ct);
    }

    public async Task<OwnerConsultationContact> GetNewGardenContactAsync(CancellationToken ct)
    {
        var owner = await RequireOwnerAsync(ct);
        await foreach (var phone in repository.OwnerContactPhones(owner.Id).WithCancellation(ct))
            if (SubmitConsultationValidator.IsValidPhone(phone))
                return new(owner.FullName, owner.Email, phone.Trim());
        return new(owner.FullName, owner.Email, null);
    }

    public async Task<PagedResult<OwnerConsultation>> ListOwnAsync(PageQuery query, CancellationToken ct)
    {
        var owner = await RequireOwnerAsync(ct);
        await pageValidator.ValidateAndThrowAsync(query, ct);
        return await repository.OwnerConsultationsAsync(owner.Id, query, ct);
    }

    public async Task<OwnerConsultation> GetOwnAsync(int id, CancellationToken ct)
    {
        var owner = await RequireOwnerAsync(ct);
        return await repository.OwnerConsultationAsync(owner.Id, id, ct)
            ?? throw new NotFoundException("Không tìm thấy yêu cầu tư vấn.");
    }

    private async Task<User> RequireOwnerAsync(CancellationToken ct)
    {
        var id = current.UserId ?? throw new AuthException("Vui lòng đăng nhập.");
        var user = await users.GetUserByIdAsync(id, ct);
        if (user is not { IsActive: true } || !user.UserRoles.Any(x => x.Role.Name == RoleNames.FarmOwner))
            throw AccessDeniedException.OutsideScope();
        return user;
    }

    private async Task<ConsultationReceipt> SaveSubmissionAsync(SubmitConsultationRequest request, int? ownerId, CancellationToken ct)
    {
        var consultation = new Consultation
        {
            OwnerId = ownerId,
            CustomerName = request.CustomerName.Trim(), Phone = request.Phone.Trim(),
            Email = request.Email!.Trim(), CropType = request.CropType!.Trim(), PreferredChannel = request.PreferredChannel,
            FarmLocation = request.FarmLocation.Trim(), FarmArea = request.FarmArea,
            ServiceNeed = request.ServiceNeed.Trim(), Content = request.Content.Trim(),
            Status = ConsultationStatus.NEW, CreatedAt = clock.GetUtcNow()
        };
        consultation.History.Add(new() { Action = ConsultationAction.SUBMITTED, UserId = ownerId, Status = consultation.Status, CreatedAt = consultation.CreatedAt });
        await repository.CreateAsync(consultation, ct);
        return new(consultation.Id, consultation.Status.ToString());
    }

    public async Task<PagedResult<ConsultationSummary>> ListAsync(ConsultationQuery query, CancellationToken ct)
    {
        var actor = await RequireReaderAsync(ct);
        await pageValidator.ValidateAndThrowAsync(query, ct);
        return await repository.ListAsync(actor.Id, actor.Admin, query, ct);
    }

    public async Task<ConsultationResponse> GetAsync(int id, CancellationToken ct)
    {
        var actor = await RequireReaderAsync(ct);
        var row = await repository.GetAsync(id, ct) ?? throw new NotFoundException("Không tìm thấy yêu cầu tư vấn.");
        if (!actor.Admin && row.EngineerId != actor.Id) throw new AccessDeniedException("Chỉ kỹ sư được phân công hoặc quản trị viên mới được xem yêu cầu tư vấn này.");
        var history = row.History.OrderBy(x => x.Id).Select(item => new
        {
            Item = item,
            Previous = ReadHistoryId(item, ConsultationAction.REASSIGNED, @"^Chuyển từ kỹ sư #([0-9]+) sang kỹ sư #"),
            Assigned = ReadHistoryId(item, ConsultationAction.ASSIGNED, @"^Nhân viên tư vấn #([0-9]+)$")
                ?? ReadHistoryId(item, ConsultationAction.REASSIGNED, @"^Chuyển từ kỹ sư #[0-9]+ sang kỹ sư #([0-9]+)$"),
            Owner = ReadHistoryId(item, ConsultationAction.CUSTOMER_BOUND, @"^Linked owner #([0-9]+) and farm #")
        }).ToArray();
        var ids = history.SelectMany(x => new[] { x.Item.UserId, x.Previous, x.Assigned, x.Owner })
            .Append(row.EngineerId).OfType<int>().Distinct().ToArray();
        var names = ids.Length == 0 ? new Dictionary<int, string>() : await repository.GetParticipantNamesAsync(ids, ct);
        string? Name(int? userId) => userId is int value ? Optional(names.GetValueOrDefault(value)) : null;
        var start = history.LastOrDefault(x => x.Item.Status == ConsultationStatus.PENDING_ACCEPTANCE &&
            x.Item.Action is ConsultationAction.ASSIGNED or ConsultationAction.REASSIGNED);
        ConsultationAssignmentAttempt? assignment = null;
        if (start != null)
        {
            var outcome = history.FirstOrDefault(x => x.Item.Id > start.Item.Id &&
                x.Item.Action is ConsultationAction.ASSIGNMENT_ACCEPTED or ConsultationAction.ASSIGNMENT_REJECTED or ConsultationAction.ASSIGNMENT_EXPIRED)?.Item;
            var status = outcome?.Action switch
            {
                ConsultationAction.ASSIGNMENT_ACCEPTED => "ACCEPTED",
                ConsultationAction.ASSIGNMENT_REJECTED => "REJECTED",
                ConsultationAction.ASSIGNMENT_EXPIRED => "EXPIRED",
                _ => "PENDING_ACCEPTANCE"
            };
            assignment = new(start.Item.Id, status, start.Item.CreatedAt, start.Item.CreatedAt + ConsultationAssignmentAttempt.ResponseWindow,
                outcome?.CreatedAt, outcome?.Notes, Name(start.Assigned));
        }
        var adjustment = await repository.GetRentalAdjustmentAsync(id, ct);
        var pendingReplace = actor.Admin && row.Status == ConsultationStatus.PENDING_ACCEPTANCE &&
            assignment is { Status: "PENDING_ACCEPTANCE" } && assignment.ResponseDeadline > clock.GetUtcNow();
        var canAssign = actor.Admin && adjustment == null &&
            (row.Status != ConsultationStatus.PENDING_ACCEPTANCE || pendingReplace) &&
            await repository.OrdinaryAssignmentBlockAsync(row, ct) == null;
        var taskCompleted = await repository.IsEngineerTaskCompletedAsync(id, ct);
        var lastRequest = history.LastOrDefault(x => x.Item.Action is
            ConsultationAction.RETURN_REQUESTED or ConsultationAction.RETURN_APPROVED or ConsultationAction.RETURN_REJECTED or
            ConsultationAction.CANCEL_REQUESTED or ConsultationAction.CANCEL_APPROVED or ConsultationAction.CANCEL_REJECTED)?.Item;
        var pendingRequest = lastRequest is { Action: ConsultationAction.RETURN_REQUESTED or ConsultationAction.CANCEL_REQUESTED } &&
            lastRequest.UserId == row.EngineerId ? lastRequest : null;
        var canSubmitRequest = !actor.Admin && pendingRequest == null;
        var canReturn = canSubmitRequest &&
            await repository.AssignmentRequestBlockAsync(row, taskCompleted, false, ct) == null;
        var canCancel = canSubmitRequest &&
            await repository.AssignmentRequestBlockAsync(row, taskCompleted, true, ct) == null;
        var canApproveRequest = actor.Admin && pendingRequest != null &&
            await repository.AssignmentRequestBlockAsync(row, taskCompleted, pendingRequest.Action == ConsultationAction.CANCEL_REQUESTED, ct) == null;
        return new(row.Id, row.CustomerName, row.Phone, row.Email, row.FarmLocation, row.FarmArea,
            row.ServiceNeed, row.Content, row.Status.ToString(), row.EngineerId, row.CreatedAt,
            history.Where(x => actor.Admin || !IsAssignmentHistory(x.Item.Action))
            .Select(x => new ConsultationHistoryResponse(x.Item.Id, x.Item.UserId, x.Item.Action.ToString(),
                x.Item.Status.ToString(), x.Item.Notes, x.Item.ContactResult, x.Item.NextAction, x.Item.CreatedAt,
                Name(x.Item.UserId), Name(x.Previous), Name(x.Assigned), Name(x.Owner))).ToArray(),
            row.OwnerId, row.FarmId, row.ProcessingChannel, row.CropType, row.PreferredChannel, Name(row.EngineerId), assignment,
            pendingReplace && canAssign, adjustment, canAssign,
            taskCompleted, canReturn, canCancel, canApproveRequest, await repository.GetZoneExpansionIdAsync(id, ct),
            await repository.GetCropConversionIdAsync(id, ct));
    }

    private static bool IsAssignmentHistory(ConsultationAction action) => action is
        ConsultationAction.ASSIGNED or ConsultationAction.REASSIGNED or ConsultationAction.CLAIMED or
        ConsultationAction.ASSIGNMENT_ACCEPTED or ConsultationAction.ASSIGNMENT_REJECTED or ConsultationAction.ASSIGNMENT_EXPIRED or ConsultationAction.ASSIGNMENT_REPLACED;

    // Assignment and binding events store their related IDs in historical notes.
    private static int? ReadHistoryId(ConsultationHistory item, ConsultationAction action, string pattern) =>
        item.Action == action && item.Notes is not null &&
        int.TryParse(Regex.Match(item.Notes, pattern).Groups[1].Value, out var id) ? id : null;

    public async Task<IReadOnlyList<ConsultationAssignmentCandidate>> AssignmentCandidatesAsync(int id, CancellationToken ct)
    {
        if (!(await RequireReaderAsync(ct)).Admin) throw new AccessDeniedException("Cần quyền quản trị viên.");
        return await repository.ListAssignmentCandidatesAsync(id, ct);
    }

    public async Task<ConsultationResponse> RequestReturnAsync(int id, ConsultationReturnRequest request, CancellationToken ct)
    {
        var engineer = await RequireEngineerAsync(ct);
        if (string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Length > 1000 || request.Reason.Contains('\0'))
            throw new ValidationException("Nhập lý do yêu cầu, tối đa 1.000 ký tự.");
        await repository.RequestReturnAsync(id, engineer, request.Reason.Trim(), request.CancelConsultation, clock.GetUtcNow(), ct);
        return await GetAsync(id, ct);
    }

    public async Task<ConsultationResponse> ReviewReturnAsync(int id, ConsultationReturnDecision request, CancellationToken ct)
    {
        var actor = await RequireReaderAsync(ct);
        if (!actor.Admin) throw new AccessDeniedException("Cần quyền quản trị viên.");
        if (request.RequestId <= 0) throw new ValidationException("Chọn yêu cầu cần xử lý.");
        await repository.ReviewReturnAsync(id, actor.Id, request, clock.GetUtcNow(), ct);
        return await GetAsync(id, ct);
    }

    public async Task<ConsultationResponse> AssignAsync(int id, AssignConsultationRequest request, CancellationToken ct)
    {
        var actor = await RequireReaderAsync(ct);
        if (!actor.Admin) throw new AccessDeniedException("Cần quyền quản trị viên.");
        if (request.EngineerId <= 0)
            throw new ValidationException("Vui lòng chọn kỹ sư cần phân công.");
        var reason = Optional(request.ReplacementReason);
        if (reason?.Length > 1000 || reason?.Contains('\0') == true)
            throw new ValidationException("Lý do phân công lại tối đa 1.000 ký tự.");
        await repository.AssignAsync(id, actor.Id, request with { ReplacementReason = reason }, ct);
        return await GetAsync(id, ct);
    }

    public async Task RespondToAssignmentAsync(int id, RespondToConsultationAssignment request, CancellationToken ct)
    {
        var engineer = await RequireEngineerAsync(ct);
        if (request.AssignmentId <= 0) throw new ValidationException("Lượt phân công không hợp lệ.");
        var reason = Optional(request.Reason);
        if (!request.Accept && (reason is null || reason.Length > 1000 || reason.Contains('\0')))
            throw new ValidationException("Nhập lý do từ chối, tối đa 1.000 ký tự.");
        await repository.RespondToAssignmentAsync(id, engineer, request with { Reason = request.Accept ? null : reason }, ct);
    }

    public async Task<ConsultationResponse> FollowUpAsync(int id, FollowUpRequest request, CancellationToken ct)
    {
        var engineer = await RequireEngineerAsync(ct);
        await followUpValidator.ValidateAndThrowAsync(request, ct);
        await repository.FollowUpAsync(id, engineer, request, clock.GetUtcNow(), ct);
        return await GetAsync(id, ct);
    }

    private async Task<int> RequireEngineerAsync(CancellationToken ct)
    {
        var id = current.UserId ?? throw new AuthException("Vui lòng đăng nhập.");
        var user = await users.GetUserByIdAsync(id, ct);
        if (user is not { IsActive: true } || !user.UserRoles.Any(x => x.Role.Name == RoleNames.FarmEngineer))
            throw new AccessDeniedException("Cần quyền kỹ sư nông nghiệp.");
        return id;
    }

    public async Task<SurveyResponse> RecordSurveyAsync(int id, SurveyRequest request, CancellationToken ct)
    {
        var engineer = await RequireEngineerAsync(ct);
        await surveyValidator.ValidateAndThrowAsync(request, ct);
        var survey = new FarmSurvey
        {
            ConsultationId = id, EngineerId = engineer, FarmName = request.FarmName.Trim(), FarmLocation = request.FarmLocation.Trim(),
            FarmArea = request.FarmArea, MonitoringNeeds = request.MonitoringNeeds.Trim(), Notes = Optional(request.Notes), CreatedAt = clock.GetUtcNow(),
            Images = EvidenceImages.Decode(request.Images),
            Zones = request.Zones.Select(x => new SurveyZone { Name = x.Name.Trim(), Crop = Optional(x.Crop), CropAgeDays = x.CropAgeDays,
                Symptoms = Optional(x.Symptoms), InstallationLocation = x.InstallationLocation?.Trim() ?? "" }).ToList()
        };
        await repository.AddSurveyAsync(survey, request.ExpectedRevision, ct);
        return ToSurveyResponse(survey);
    }

    public async Task<PagedResult<SurveySummary>> ListSurveysAsync(int id, PageQuery query, CancellationToken ct)
    {
        await EnsureRecordReadAsync(id, ct);
        await pageValidator.ValidateAndThrowAsync(query, ct);
        return await repository.ListSurveysAsync(id, query, ct);
    }

    public async Task<SurveyResponse> GetSurveyAsync(int id, int surveyId, CancellationToken ct)
    {
        await EnsureRecordReadAsync(id, ct);
        return ToSurveyResponse(await repository.GetSurveyAsync(id, surveyId, ct) ?? throw new NotFoundException("Không tìm thấy khảo sát."));
    }

    private static string? Optional(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    public async Task<PagedResult<ConsultationSummary>> FarmConsultationsAsync(int farmId, PageQuery query, CancellationToken ct)
    {
        var id = current.UserId ?? throw new AuthException("Vui lòng đăng nhập.");
        var user = await users.GetUserByIdAsync(id, ct);
        if (user is not { IsActive: true }) throw new AccessDeniedException("Bạn không có quyền truy cập.");
        var admin = user.UserRoles.Any(x => x.Role.Name == RoleNames.FarmAdministrator);
        if (!admin && !await farms.IsUserAssignedToFarmAsync(id, farmId, ct)) throw AccessDeniedException.OutsideScope();
        await pageValidator.ValidateAndThrowAsync(query, ct);
        return await repository.FarmConsultationsAsync(farmId, id, admin, query, ct);
    }

    public async Task<ConsultationResponse> BindCustomerAsync(int id, CustomerFarmRequest request, CancellationToken ct)
    {
        var actor = await RequireReaderAsync(ct);
        if (!actor.Admin) throw new AccessDeniedException("Cần quyền quản trị viên.");
        if (request.OwnerId <= 0 || request.FarmId <= 0) throw new ValidationException("Mã chủ nông trại và mã nông trại phải là số dương.");
        await repository.BindCustomerAsync(id, actor.Id, request, clock.GetUtcNow(), ct);
        return await GetAsync(id, ct);
    }

    private async Task<(int Id, bool Admin)> RequireReaderAsync(CancellationToken ct)
    {
        var id = current.UserId ?? throw new AuthException("Vui lòng đăng nhập.");
        var user = await users.GetUserByIdAsync(id, ct);
        if (user is not { IsActive: true }) throw new AccessDeniedException("Bạn không có quyền truy cập.");
        var admin = user.UserRoles.Any(x => x.Role.Name == RoleNames.FarmAdministrator);
        if (!admin && !user.UserRoles.Any(x => x.Role.Name == RoleNames.FarmEngineer)) throw new AccessDeniedException("Bạn không có quyền truy cập.");
        return (id, admin);
    }

    public async Task EnsureRecordReadAsync(int consultationId, CancellationToken ct)
    {
        var id = current.UserId ?? throw new AuthException("Vui lòng đăng nhập.");
        var user = await users.GetUserByIdAsync(id, ct);
        if (user is not { IsActive: true }) throw new AccessDeniedException("Bạn không có quyền truy cập.");
        var row = await repository.GetAsync(consultationId, ct) ?? throw new NotFoundException("Không tìm thấy yêu cầu tư vấn.");
        var roles = user.UserRoles.Select(x => x.Role.Name).ToArray();
        if (roles.Contains(RoleNames.FarmAdministrator) || roles.Contains(RoleNames.FarmEngineer) && row.EngineerId == id) return;
        if (roles.Contains(RoleNames.FarmOwner) && row.OwnerId == id && row.FarmId is int farmId && await farms.IsUserAssignedToFarmAsync(id, farmId, ct)) return;
        throw AccessDeniedException.OutsideScope();
    }
    private static SurveyResponse ToSurveyResponse(FarmSurvey x) => new(x.Id, x.ConsultationId, x.Revision, x.EngineerId,
        x.FarmName, x.FarmLocation, x.FarmArea, x.MonitoringNeeds, x.Notes, x.CreatedAt,
        x.Zones.OrderBy(z => z.Id).Select(z => new SurveyZoneResponse(z.Id, z.Name, z.Crop, z.CropAgeDays, z.Symptoms, z.InstallationLocation)).ToArray(), EvidenceImages.Encode(x.Images));
}
