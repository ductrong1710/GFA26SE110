using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.TechnicalSupport;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;
public sealed partial class OperationsRepository(AppDbContext db, TimeProvider clock) : IOperationsRepository
{
    private async Task<string[]> Roles(int actor, CancellationToken ct) => await db.UserRoles
        .Where(x => x.UserId == actor && x.User.IsActive).Select(x => x.Role.Name).ToArrayAsync(ct);
    private async Task Admin(int actor, CancellationToken ct)
    { if (!(await Roles(actor,ct)).Contains(RoleNames.FarmAdministrator)) throw new AccessDeniedException("Cần quyền quản trị viên."); }
    private Task<ServiceJob> Job(int actor, int id, bool write, CancellationToken ct) =>
        ServiceJobStaffAccess.GetAsync(db, actor, id, write, ct);
    private static void Revision(ServiceJob job, int revision)
    { if (revision != job.Revision) throw new ConflictException("Công việc đã thay đổi. Vui lòng tải lại phiên bản hiện tại."); }
    private static void History(ServiceJob job,int actor,ServiceJobAction action,string note,DateTimeOffset now) =>
        job.History.Add(new() {UserId=actor,TechnicianId=job.TechnicianId,Action=action,Note=note,ScheduledAt=job.ScheduledAt,ScheduledEndAt=job.ScheduledEndAt,CreatedAt=now});
    public async Task<object> CalendarAsync(int actor, DateTimeOffset from, DateTimeOffset to, int? technicianId, CancellationToken ct)
    {
        var roles = await Roles(actor,ct); var admin = roles.Contains(RoleNames.FarmAdministrator);
        if (!admin && !roles.Contains(RoleNames.Technician)) throw new AccessDeniedException("Bạn không có quyền truy cập lịch này.");
        if (!admin && technicianId.HasValue && technicianId != actor) throw new AccessDeniedException("Chỉ được truy cập lịch của bạn.");
        technicianId = admin ? technicianId : actor;
        from = from.ToUniversalTime();
        to = to.ToUniversalTime();
        var now = clock.GetUtcNow();
        var installations = await db.InstallationJobs.AsNoTracking().Where(x => (!technicianId.HasValue || x.TechnicianId == technicianId) &&
            (x.TripStartAt ?? x.ScheduledAt) < to &&
            x.Status != InstallationJobStatus.DECLINED && x.Status != InstallationJobStatus.ACCEPTANCE_EXPIRED &&
            (x.Status != InstallationJobStatus.PENDING_ACCEPTANCE || x.AcceptanceDeadlineAt > now) &&
            (x.TripEndAt ?? (x.ScheduledEndAt > x.ScheduledAt ? x.ScheduledEndAt : x.ScheduledAt.AddHours(2))) > from)
            .Select(x => new { x.Id, Type = "INSTALLATION", x.TechnicianId, x.ScheduledAt, x.TripStartAt, x.TripEndAt,
                EndAt = x.ScheduledEndAt > x.ScheduledAt ? x.ScheduledEndAt : x.ScheduledAt.AddHours(2),
                Status = x.Status.CurrentStatus().ToString(), x.InstallationRequest.FarmId, FarmName = x.InstallationRequest.Farm.Name, Address = x.InstallationRequest.ProposalId == null ? x.InstallationRequest.Farm.Description : x.InstallationRequest.Proposal.Survey.FarmLocation, Customer = x.InstallationRequest.ProposalId == null ? x.InstallationRequest.Owner.FullName : x.InstallationRequest.Proposal.Consultation.CustomerName, Phone = x.InstallationRequest.ProposalId == null ? null : x.InstallationRequest.Proposal.Consultation.Phone, x.Revision,
                HasFieldTrip = x.TripPlanJson != null || db.Set<InstallationTrip>().Any(t => t.JobId == x.Id) }).ToArrayAsync(ct);
        var periodStart = from;
        var services = await (from x in TechnicianCalendar.ReservedServices(db, now).AsNoTracking()
            where (!technicianId.HasValue || x.TechnicianId == technicianId) && (x.DepartureAt ?? x.ScheduledAt) < to &&
                ((x.DepartureAt.HasValue || x.ScheduledEndAt > x.ScheduledAt ? x.ScheduledEndAt : x.ScheduledAt.AddHours(2)) > periodStart ||
                    x.Status == ServiceJobStatus.RETURNING_TO_HQ && now >= periodStart)
            join contract in db.RentalContracts on
                (x.RentalDeviceAssignmentId != null ? x.RentalDeviceAssignment!.ContractId : x.Incident!.ElectronicRental!.RentalContractId) equals (int?)contract.Id
            let request = contract.InstallationJob.InstallationRequest
            select new { x.Id, Type = x.Type.ToString(), x.TechnicianId, x.ScheduledAt, TripStartAt = x.DepartureAt,
                EndAt = x.DepartureAt.HasValue || x.ScheduledEndAt > x.ScheduledAt ? x.ScheduledEndAt : x.ScheduledAt.AddHours(2),
                CalendarEndAt = x.Status == ServiceJobStatus.RETURNING_TO_HQ && x.ScheduledEndAt < now ? now :
                    (x.DepartureAt.HasValue || x.ScheduledEndAt > x.ScheduledAt ? x.ScheduledEndAt : x.ScheduledAt.AddHours(2)),
                OverdueReturn = x.Status == ServiceJobStatus.RETURNING_TO_HQ && x.ScheduledEndAt < now,
                Status = x.Status.ToString(), contract.FarmId, FarmName = request.Farm.Name,
                Address = request.ProposalId == null ? request.Farm.Description : request.Proposal.Survey.FarmLocation,
                Customer = request.ProposalId == null ? request.Owner.FullName : request.Proposal.Consultation.CustomerName,
                Phone = request.ProposalId == null ? null : request.Proposal.Consultation.Phone, x.Revision }).ToArrayAsync(ct);
        var fieldTrips = await FieldCalendarAsync(technicianId, from, to, now, ct);
        return new { From = from, To = to, TravelBufferMinutes = 30, Installations = installations, Services = services, FieldTrips = fieldTrips };
    }
    public async Task<object> AvailableAsync(int actor, DateTimeOffset from, DateTimeOffset to, string? excludeType, int? excludeId, CancellationToken ct,
        bool installationTrip = false, DateTimeOffset? fieldAppointment = null)
    {
        await Admin(actor,ct);
        if ((!installationTrip && to - from > TimeSpan.FromHours(24)) || excludeType is not (null or "INSTALLATION" or "SERVICE")) throw new ValidationException("Lịch hẹn hoặc loại công việc cần loại trừ không hợp lệ.");
        var techs = await db.Users.AsNoTracking().Where(x => x.IsActive && x.UserRoles.Any(r => r.Role.Name == RoleNames.Technician))
            .OrderBy(x => x.FullName).ThenBy(x => x.Id).Select(x => new { x.Id, x.FullName }).ToArrayAsync(ct);
        var free = new List<object>();
        var unavailable = new List<object>();
        var now = clock.GetUtcNow();
        var declined = excludeType == "SERVICE" && excludeId.HasValue
            ? await db.Set<ServiceJobHistory>().Where(x => x.JobId == excludeId && x.Action == ServiceJobAction.DECLINED)
                .Select(x => x.TechnicianId).ToHashSetAsync(ct) : [];
        foreach (var tech in techs)
        {
            var installationId = excludeType == "INSTALLATION" ? excludeId : null;
            var serviceId = excludeType == "SERVICE" ? excludeId : null;
            var reason = declined.Contains(tech.Id) ? "Kỹ thuật viên đã từ chối công việc này." :
                installationTrip ? await Mf01Calendar.ConflictAsync(db, tech.Id, from, to, installationId, serviceId,
                    ct, now, true, fieldAppointment: fieldAppointment) :
                await TechnicianCalendar.ConflictAsync(db, tech.Id, from, to, installationId, serviceId,
                    ct, now, false, fieldAppointment: fieldAppointment);
            if (reason is null) free.Add(tech);
            else unavailable.Add(new { tech.Id, tech.FullName, Reason = reason });
        }
        return new { From = from, To = to, Recommended = free.FirstOrDefault(), Technicians = free, UnavailableTechnicians = unavailable };
    }
    public async Task<object> LeadsAsync(int actor, DateTimeOffset from, DateTimeOffset to, PageQuery query, CancellationToken ct)
    {
        var roles = await Roles(actor,ct);
        if (!roles.Contains(RoleNames.FarmAdministrator) && !roles.Contains(RoleNames.FarmEngineer)) throw new AccessDeniedException("Bạn không có quyền xem danh sách tư vấn.");
        var rows = db.Consultations.AsNoTracking().Where(x => x.CreatedAt >= from && x.CreatedAt < to);
        if (!string.IsNullOrWhiteSpace(query.Search)) rows = rows.Where(x => x.CustomerName.Contains(query.Search) || x.Phone.Contains(query.Search));
        return new { Total = await rows.CountAsync(ct), query.Page, query.PageSize, Items = await rows.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
            .Skip((query.Page-1)*query.PageSize).Take(query.PageSize).Select(x => new { x.Id, x.CustomerName, x.Phone, x.FarmLocation, x.ServiceNeed, x.Content, x.CreatedAt }).ToArrayAsync(ct) };
    }
    public async Task<object> PlansAsync(int actor, int jobId, CancellationToken ct)
    { await Job(actor,jobId,false,ct); return await db.ServicePlans.AsNoTracking().Where(x => x.JobId == jobId).OrderByDescending(x => x.Id).Select(x => new { x.Id, x.JobId, Status = x.Status.ToString(), x.MaterialSerialId, x.SpareCode, x.RemovedAt, x.RemovalNote, x.InstalledAt, x.CheckedAt, x.FieldVerification, x.VerifiedById, SensorTest = db.Set<InstallationDeviceSetup>().Any(s => s.ServicePlanId == x.Id && s.SensorNodeId != null) && db.Set<InstallationGatewayConfiguration>().Any(c => c.ServicePlanId == x.Id), AwaitingAck = db.Set<InstallationGatewayConfiguration>().Any(c => c.ServicePlanId == x.Id && (c.UavGatewayAcknowledgedAt == null || c.SensorGatewayAcknowledgedAt == null)), x.Note, x.ReviewNote, x.TechnicianId, x.ReviewerId, x.CreatedAt, x.ReviewedAt, x.SensorNodeId, x.UavId, x.GatewayId, x.TotalVnd, x.PriceLinesJson, x.EvidenceJson, x.OwnerApproved, x.OwnerDecisionById, x.OwnerDecisionAt, x.OwnerDecisionNote }).ToArrayAsync(ct); }
    public async Task<object> ProposeAsync(int actor, int jobId, ProposeServicePlan request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Note) || request.Note.Length > 2000 || request.Lines is null || request.Lines.Length > 100)
            throw new ValidationException("Nhập ghi chú và tối đa 100 dòng báo giá.");
        var targetCount = new[] {request.SensorNodeId,request.UavId,request.GatewayId}.Count(x => x.HasValue);
        if (targetCount > 1) throw new ValidationException("Chọn tối đa một thiết bị thay thế.");
        await using var transaction = await db.Database.BeginTransactionAsync(ct); await FlightReservation.LockAsync(db,ct);
        var job = await Job(actor,jobId,true,ct); Revision(job,request.ExpectedRevision);
        if (!(await Roles(actor,ct)).Contains(RoleNames.Technician) || job.TechnicianId != actor) throw new AccessDeniedException("Cần kỹ thuật viên được phân công.");
        if (job.Status is not (ServiceJobStatus.IN_PROGRESS or ServiceJobStatus.REWORK)) throw new ConflictException("Bắt đầu công việc trước khi đề xuất phương án.");
        if (await db.ServicePlans.AnyAsync(x => x.JobId == jobId && x.Status != ServicePlanStatus.REJECTED && x.Status != ServicePlanStatus.APPLIED && x.Status != ServicePlanStatus.SUPERSEDED,ct)) throw new ConflictException("Công việc này đã có phương án đang chờ.");
        ReplacementOption? spare = null;
        if (request.MaterialSerialId is int materialId)
        {
            if (targetCount != 0 || !job.ElectronicAcceptance || job.RentalDeviceAssignmentId != null)
                throw new BusinessRuleException("Chọn một spare cho công việc thay serial điện tử.");
            spare = await ElectronicServiceReplacement.Options(db, job).SingleOrDefaultAsync(x => x.MaterialSerialId == materialId, ct)
                ?? throw new ConflictException("Spare chưa được xuất đúng SKU cho kỹ thuật viên của công việc.");
        }
        RentalDeviceAssignment? old = null;
        if (job.RentalDeviceAssignmentId is null)
        {
            if (targetCount != 0) throw new BusinessRuleException("Công việc này chỉ hỗ trợ sửa thiết bị theo hợp đồng điện tử.");
            await ServiceJobRental.CheckInstalledEquipmentAsync(db, job, clock.GetUtcNow(), ct);
        }
        else
        {
            var successor = await db.ServiceDeviceReplacements.Where(x => x.JobId == jobId).OrderByDescending(x => x.Id)
                .Select(x => (int?)x.NewAssignmentId).FirstOrDefaultAsync(ct);
            var currentAssignmentId = successor ?? job.RentalDeviceAssignmentId;
            old = await db.RentalDeviceAssignments.Include(x => x.Contract).SingleAsync(x => x.Id == currentAssignmentId, ct);
            if (old.ReturnedAt != null || old.Contract.Status == RentalStatus.ENDED) throw new ConflictException("Thiết bị không còn được cấp.");
        }
        if (targetCount == 1)
        {
            if (!await ReportableRentalEquipment.UnclaimedLegacyDevices(db).AnyAsync(x => x.Id == old!.Id, ct))
                throw new ConflictException("Thiết bị không còn đủ điều kiện thay theo hồ sơ thuê cũ.");
            await CropConversionRepository.GuardReplacementAsync(db, old!.Id, ct);
            if (old.SensorNodeId.HasValue != request.SensorNodeId.HasValue || old.UavId.HasValue != request.UavId.HasValue || old.GatewayId.HasValue != request.GatewayId.HasValue) throw new BusinessRuleException("Thiết bị thay thế phải cùng loại.");
            var eligible = request.SensorNodeId is int s ? await db.SensorNodes.AnyAsync(x => x.Id == s && x.IsActive && x.Zone.FarmId == old.Contract.FarmId,ct)
                : request.UavId is int u ? await db.Uavs.AnyAsync(x => x.Id == u && x.IsActive,ct) : await db.Gateways.AnyAsync(x => x.Id == request.GatewayId && x.IsActive,ct);
            if (!eligible || await ReservedAsync(request.SensorNodeId,request.UavId,request.GatewayId,ct) || await db.ServicePlans.AnyAsync(x => (x.Status == ServicePlanStatus.PROPOSED || x.Status == ServicePlanStatus.APPROVED || x.Status == ServicePlanStatus.EXECUTED) && (request.SensorNodeId != null && x.SensorNodeId == request.SensorNodeId || request.UavId != null && x.UavId == request.UavId || request.GatewayId != null && x.GatewayId == request.GatewayId),ct)) throw new ConflictException("Thiết bị thay thế không khả dụng.");
        }
        var prices = new List<PlanPriceSnapshot>();
        foreach (var line in request.Lines)
        {
            if (line is null || line.Quantity is < 1 or > 1000 || string.IsNullOrWhiteSpace(line.Reason) || line.Reason.Length > 1000) throw new ValidationException("Mỗi dòng cần số lượng từ 1 đến 1.000 và lý do bảo hành hoặc thu phí.");
            var price = await db.PublicContent.AsNoTracking().SingleOrDefaultAsync(x => x.Id == line.PublicContentId && x.Kind == PublicContentKind.COMPONENT && x.Published && x.ReplacementPriceVnd != null,ct) ?? throw new BusinessRuleException("Chọn giá thay thế đã công bố.");
            prices.Add(new(price.Id,price.Revision,price.Title,line.Quantity,price.ReplacementPriceVnd!.Value,line.Warranty,line.Reason.Trim()));
        }
        var plan = new ServicePlan { JobId = jobId, MaterialSerialId = spare?.MaterialSerialId, SpareCode = spare?.Code, OldAssignmentId = old?.Id, TechnicianId = actor, SensorNodeId = request.SensorNodeId, UavId = request.UavId, GatewayId = request.GatewayId,
            Note = request.Note.Trim(), CreatedAt = clock.GetUtcNow(), PriceLinesJson = JsonSerializer.Serialize(prices), TotalVnd = prices.Sum(x => x.TotalVnd) };
        if (plan.TotalVnd >= 10000000000000000m) throw new ValidationException("Tổng tiền vượt quá giới hạn được hỗ trợ.");
        db.ServicePlans.Add(plan); job.Revision++;
        History(job,actor,ServiceJobAction.PLAN_PROPOSED,plan.Note,clock.GetUtcNow());
        await WorkflowNotifications.AddForRoleAsync(db,RoleNames.FarmAdministrator,"Phương án dịch vụ chờ phê duyệt",$"Xem phương án dịch vụ cho công việc #{jobId}.",clock.GetUtcNow(),ct);
        await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct); return await PlansAsync(actor,jobId,ct);
    }
    private async Task<bool> ReservedAsync(int? sensor, int? uav, int? gateway, CancellationToken ct) =>
        await db.InstallationDeviceAllocations.AnyAsync(x => x.ReleasedAt == null &&
            (sensor != null && x.SensorNodeId == sensor || uav != null && x.UavId == uav || gateway != null && x.GatewayId == gateway), ct) ||
        await FarmAccessQuery.Mf01ClaimedSetups(db).AnyAsync(x => x.ReleasedAt == null &&
            (sensor != null && x.SensorNodeId == sensor || uav != null && x.UavId == uav || gateway != null && x.GatewayId == gateway), ct);
    public async Task<object> ReviewAsync(int actor, int planId, ReviewServicePlan request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Note) || request.Note.Length > 2000) throw new ValidationException("Vui lòng nhập ghi chú xét duyệt.");
        await using var transaction = await db.Database.BeginTransactionAsync(ct); await FlightReservation.LockAsync(db,ct); await Admin(actor,ct);
        var plan = await db.ServicePlans.SingleOrDefaultAsync(x => x.Id == planId,ct) ?? throw new NotFoundException("Không tìm thấy phương án.");
        var job = await Job(actor,plan.JobId,true,ct); Revision(job,request.ExpectedRevision);
        var withdraw = job.ElectronicAcceptance && plan.Status == ServicePlanStatus.APPROVED && !request.Approve;
        if ((!withdraw && plan.Status != ServicePlanStatus.PROPOSED) || job.Status is not (ServiceJobStatus.IN_PROGRESS or ServiceJobStatus.REWORK))
            throw new ConflictException("Phương án không ở trạng thái chờ duyệt.");
        var now = clock.GetUtcNow();
        if (withdraw && plan.RemovedAt != null) throw new ConflictException("Đã ghi nhận tháo thiết bị. Hãy xử lý tiếp trên phương án này.");
        if (withdraw)
        {
            plan.Status = ServicePlanStatus.SUPERSEDED;
            History(job, actor, ServiceJobAction.PLAN_WITHDRAWN, $"Thu hồi phương án #{planId}: {request.Note.Trim()}", now);
        }
        else
        {
            plan.Status = request.Approve ? ServicePlanStatus.APPROVED : ServicePlanStatus.REJECTED;
            plan.ReviewerId = actor;
            plan.ReviewedAt = now;
            plan.ReviewNote = request.Note.Trim();
            History(job, actor, request.Approve ? ServiceJobAction.PLAN_APPROVED : ServiceJobAction.PLAN_REJECTED, plan.ReviewNote, now);
        }
        job.Revision++;
        if (job.ElectronicAcceptance && plan.TotalVnd > 0 && (request.Approve || withdraw))
        {
            var contract = await ServiceJobRental.ContractFor(db, job.Id).SingleAsync(ct);
            await ServiceJobRental.NotifyOwnerAsync(db, contract, withdraw ? "Đã thu hồi báo giá" : "Báo giá dịch vụ chờ xác nhận",
                $"Xem phương án #{planId} của công việc dịch vụ #{job.Id}.", now, ct);
        }
        await WorkflowNotifications.AddForUserAsync(db, job.TechnicianId, "Đã xét duyệt phương án dịch vụ",
            $"Xem quyết định cho phương án #{planId} của công việc dịch vụ #{job.Id}.", now, ct);
        await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct); return await PlansAsync(actor,job.Id,ct);
    }
    private async Task RequireQuoteOwnerAsync(int actor, int jobId, CancellationToken ct)
    {
        if (!await ServiceJobRental.IsCurrentOwnerAsync(db, jobId, actor, ct) ||
            !await db.ServiceJobs.AnyAsync(j => j.Id == jobId && j.ElectronicAcceptance, ct))
            throw new AccessDeniedException("Chỉ chủ hợp đồng còn quyền tại nông trại mới được xem và phản hồi báo giá điện tử.");
    }

    public async Task<object> QuotesAsync(int actor, int jobId, CancellationToken ct)
    {
        await RequireQuoteOwnerAsync(actor, jobId, ct);
        return await db.ServicePlans.AsNoTracking().Where(p => p.JobId == jobId && p.TotalVnd > 0 &&
            p.Status != ServicePlanStatus.PROPOSED && (p.Status != ServicePlanStatus.REJECTED || p.OwnerApproved == false))
            .OrderByDescending(p => p.Id).Select(p => new { p.Id, p.JobId, Status = p.Status.ToString(), p.Note, p.PriceLinesJson,
                p.TotalVnd, p.OwnerApproved, p.OwnerDecisionById, p.OwnerDecisionAt, p.OwnerDecisionNote }).ToArrayAsync(ct);
    }

    public async Task<object> RespondToQuoteAsync(int actor, int planId, QuoteResponseRequest request, CancellationToken ct)
    {
        if (request.Approve is null || request.Note?.Length > 2000 ||
            (request.Approve == false && string.IsNullOrWhiteSpace(request.Note)))
            throw new BusinessRuleException("Chọn phản hồi hợp lệ và nhập lý do khi từ chối, tối đa 2.000 ký tự.");
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await FlightReservation.LockAsync(db, ct);
        var plan = await db.ServicePlans.SingleOrDefaultAsync(p => p.Id == planId, ct) ?? throw new NotFoundException("Không tìm thấy báo giá.");
        var job = await db.ServiceJobs.FromSqlInterpolated($"SELECT * FROM service_jobs WHERE id = {plan.JobId} FOR UPDATE").SingleAsync(ct);
        await RequireQuoteOwnerAsync(actor, job.Id, ct);
        Revision(job, request.ExpectedRevision);
        if (job.Status is not (ServiceJobStatus.IN_PROGRESS or ServiceJobStatus.REWORK) || plan.Status != ServicePlanStatus.APPROVED ||
            plan.OwnerApproved.HasValue || plan.TotalVnd <= 0)
            throw new ConflictException("Báo giá đã thay đổi. Vui lòng xem phiên bản mới nhất.");
        var approved = request.Approve.Value;
        var now = clock.GetUtcNow();
        plan.OwnerApproved = approved;
        plan.OwnerDecisionById = actor;
        plan.OwnerDecisionAt = now;
        plan.OwnerDecisionNote = request.Note?.Trim();
        if (!approved) plan.Status = ServicePlanStatus.REJECTED;
        job.Revision++;
        var message = approved ? "Chủ hợp đồng đã đồng ý báo giá" : "Chủ hợp đồng đã từ chối báo giá";
        History(job, actor, approved ? ServiceJobAction.QUOTE_ACCEPTED : ServiceJobAction.QUOTE_DECLINED,
            $"{message} #{planId}. {plan.OwnerDecisionNote}".TrimEnd(), now);
        await WorkflowNotifications.AddForUserAsync(db, job.TechnicianId, message, $"Xem công việc dịch vụ #{job.Id}.", now, ct);
        await WorkflowNotifications.AddForRoleAsync(db, RoleNames.FarmAdministrator, message, $"Xem công việc dịch vụ #{job.Id}.", now, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return await QuotesAsync(actor, job.Id, ct);
    }

    public async Task<object> ExecuteAsync(int actor, int planId, ExecuteServicePlan request, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct); await FlightReservation.LockAsync(db,ct);
        var plan = await db.ServicePlans.SingleOrDefaultAsync(x => x.Id == planId,ct) ?? throw new NotFoundException("Không tìm thấy phương án.");
        var job = await Job(actor,plan.JobId,true,ct); Revision(job,request.ExpectedRevision);
        if (!(await Roles(actor,ct)).Contains(RoleNames.Technician) || job.TechnicianId != actor) throw new AccessDeniedException("Cần kỹ thuật viên được phân công.");
        if (plan.Status != ServicePlanStatus.APPROVED || job.Status is not (ServiceJobStatus.IN_PROGRESS or ServiceJobStatus.REWORK)) throw new ConflictException("Quản trị viên phải duyệt phương án trước khi thực hiện.");
        if (!job.ElectronicAcceptance) PaperEvidence.Required(request.SignedAgreement, "thỏa thuận dịch vụ");
        else if (plan.TotalVnd > 0 && plan.OwnerApproved != true)
            throw new ConflictException("Chờ chủ hợp đồng đồng ý báo giá này trước khi thực hiện.");
        if (plan.MaterialSerialId != null)
        {
            var now = clock.GetUtcNow();
            var action = await ElectronicServiceReplacement.AdvanceAsync(db, job, plan, request, actor, now, ct);
            History(job, actor, ServiceJobAction.PLAN_EXECUTED, action, now);
            job.Revision++;
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return await PlansAsync(actor, job.Id, ct);
        }
        if (plan.SensorNodeId.HasValue || plan.UavId.HasValue || plan.GatewayId.HasValue)
        { PaperEvidence.Required(request.OldDeviceImages,"old device serial"); PaperEvidence.Required(request.NewDeviceImages,"new device serial"); }
        else { EvidenceImages.Decode(request.OldDeviceImages); EvidenceImages.Decode(request.NewDeviceImages); }
        plan.Status = ServicePlanStatus.EXECUTED; plan.EvidenceJson = job.ElectronicAcceptance ? "{}" : JsonSerializer.Serialize(request); job.Revision++;
        plan.TechnicianId = actor;
        History(job,actor,ServiceJobAction.PLAN_EXECUTED,job.ElectronicAcceptance ? $"Đã thực hiện phương án điện tử #{planId}." : $"Đã thực hiện phương án #{planId} và đính kèm chứng từ giấy đã ký cùng minh chứng thiết bị.",clock.GetUtcNow());
        await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct); return await PlansAsync(actor,job.Id,ct);
    }
}
