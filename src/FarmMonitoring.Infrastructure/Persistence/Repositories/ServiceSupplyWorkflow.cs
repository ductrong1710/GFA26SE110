using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.TechnicalSupport;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;
public sealed partial class OperationsRepository
{
    public async Task<object> SuppliesAsync(int actor, int jobId, CancellationToken ct)
    {
        await Job(actor, jobId, false, ct);
        return await db.ServiceSupplyRequests.AsNoTracking().Where(x => x.JobId == jobId).OrderByDescending(x => x.Id)
            .Select(x => new { x.Id, x.JobId, x.PlanId, x.TechnicianId, Status = x.Status.ToString(), x.Revision, x.Note, x.ReviewNote, x.ReviewedById, x.CreatedAt, x.ReviewedAt, x.ReceivedAt, x.ReturnedAt,
                Plan = db.ServicePlans.Where(p => p.Id == x.PlanId).Select(p => new { p.Version, p.SensorNodeId, p.UavId, p.GatewayId,
                    DeviceCode = p.SensorNodeId != null ? db.SensorNodes.Where(d => d.Id == p.SensorNodeId).Select(d => d.DeviceCode).FirstOrDefault() :
                        p.UavId != null ? db.Uavs.Where(d => d.Id == p.UavId).Select(d => d.Code).FirstOrDefault() :
                        db.Gateways.Where(d => d.Id == p.GatewayId).Select(d => d.Code).FirstOrDefault() }).FirstOrDefault(),
                Lines = x.Lines.OrderBy(l => l.PlanLineNumber).Select(l => new { l.Id, l.PlanLineNumber, l.Name, l.Requested, l.Approved, l.Received, l.Used }).ToArray() }).ToArrayAsync(ct);
    }
    public async Task<object> RequestSupplyAsync(int actor, int jobId, SupplyRequest request, CancellationToken ct)
    {
        Note(request.Note); await using var tx = await WorkflowTransaction.BeginAsync(db, ct); await FlightReservation.LockAsync(db, ct);
        var job = await Job(actor, jobId, true, ct); Revision(job, request.ExpectedRevision); await Writable(job, ct);
        if (!(await Roles(actor, ct)).Contains(RoleNames.Technician) || job.TechnicianId != actor) throw new AccessDeniedException("Assigned technician required.");
        var plan = await db.ServicePlans.SingleOrDefaultAsync(x => x.Id == request.PlanId && x.JobId == jobId, ct) ?? throw new NotFoundException("Plan not found.");
        if (plan.Status != ServicePlanStatus.APPROVED || plan.TotalVnd > 0 && (plan.OwnerApprovedAt is null || plan.OwnerApprovedById is null)) throw new ConflictException("Approved plan and any required owner consent first.");
        if (await db.ServiceSupplyRequests.AnyAsync(x => x.PlanId == plan.Id && (x.Status == ServiceSupplyStatus.REQUESTED || x.Status == ServiceSupplyStatus.APPROVED || x.Status == ServiceSupplyStatus.RECEIVED || x.Status == ServiceSupplyStatus.CONSUMED), ct)) throw new ConflictException("Materials already requested or used for this plan.");
        var lines = Prices(plan).Select((p, i) => new { Price = p, Number = i + 1 }).Where(x => x.Price.Kind is "DEVICE" or "COMPONENT")
            .Select(x => new ServiceSupplyLine { PlanLineNumber = x.Number, Name = x.Price.Name, Requested = x.Price.Quantity }).ToList();
        if (plan.HandlingType == "REPLACEMENT") lines.Add(new() { PlanLineNumber = 0, Name = "Replacement serial specified by approved plan", Requested = 1 });
        if (lines.Count == 0) throw new BusinessRuleException("This plan needs no materials.");
        db.ServiceSupplyRequests.Add(new() { JobId = jobId, PlanId = plan.Id, TechnicianId = actor, Note = request.Note.Trim(), CreatedAt = clock.GetUtcNow(), Lines = lines });
        job.Revision++; History(job, actor, ServiceJobAction.SUPPLY_REQUESTED, request.Note, clock.GetUtcNow());
        await WorkflowNotifications.AddForRoleAsync(db, RoleNames.FarmAdministrator, "Materials requested", $"Job #{jobId}", clock.GetUtcNow(), ct);
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return await SuppliesAsync(actor, jobId, ct);
    }
    public async Task<object> DecideSupplyAsync(int actor, int jobId, int requestId, string action, SupplyDecision request, CancellationToken ct)
    {
        Note(request.Note); await using var tx = await WorkflowTransaction.BeginAsync(db, ct); await FlightReservation.LockAsync(db, ct);
        var job = await Job(actor, jobId, true, ct); Revision(job, request.ExpectedRevision);
        var supply = await db.ServiceSupplyRequests.Include(x => x.Lines).SingleOrDefaultAsync(x => x.Id == requestId && x.JobId == jobId, ct) ?? throw new NotFoundException("Supply request not found.");
        var plan = await db.ServicePlans.SingleAsync(x => x.Id == supply.PlanId, ct);
        if (supply.Revision == int.MaxValue) throw new ConflictException("Supply revision limit reached.");
        if (action != "return") { await Writable(job, ct); if (plan.Status != ServicePlanStatus.APPROVED) throw new ConflictException("Plan approval is no longer valid."); }
        ServiceJobAction history;
        if (action == "review")
        {
            await Admin(actor, ct);
            if (supply.Status != ServiceSupplyStatus.REQUESTED) throw new ConflictException("Request is no longer pending.");
            if (request.Approve && supply.TechnicianId != job.TechnicianId) throw new ConflictException("Cancel the previous technician's request before approving a new one.");
            if (request.Approve && plan.HandlingType == "REPLACEMENT")
            {
                if (!await new ServiceReplacementRepository(db).TargetAvailableAsync(jobId, plan, ct)) throw new ConflictException("Replacement serial has been reserved or is unavailable.");
            }
            supply.Status = request.Approve ? ServiceSupplyStatus.APPROVED : ServiceSupplyStatus.REJECTED;
            foreach (var line in supply.Lines) line.Approved = request.Approve ? line.Requested : 0;
            supply.ReviewedById = actor; supply.ReviewedAt = clock.GetUtcNow(); supply.ReviewNote = request.Note.Trim();
            history = request.Approve ? ServiceJobAction.SUPPLY_APPROVED : ServiceJobAction.SUPPLY_REJECTED;
        }
        else if (action == "receive")
        {
            if (!(await Roles(actor, ct)).Contains(RoleNames.Technician) || job.TechnicianId != actor || supply.TechnicianId != actor) throw new AccessDeniedException("Assigned receiving technician required.");
            if (supply.Status != ServiceSupplyStatus.APPROVED) throw new ConflictException("Administrator approval required before receipt.");
            if (plan.HandlingType == "REPLACEMENT" && !await new ServiceReplacementRepository(db).TargetAvailableAsync(jobId, plan, ct))
                throw new ConflictException("Approved replacement serial is no longer available.");
            supply.Status = ServiceSupplyStatus.RECEIVED; supply.ReceivedAt = clock.GetUtcNow();
            foreach (var line in supply.Lines) line.Received = line.Approved;
            history = ServiceJobAction.SUPPLY_RECEIVED;
        }
        else if (action == "return")
        {
            await Admin(actor, ct);
            if (supply.Status is not (ServiceSupplyStatus.RECEIVED or ServiceSupplyStatus.REQUESTED or ServiceSupplyStatus.APPROVED)) throw new ConflictException("Only unused materials can be returned/cancelled.");
            if (supply.Lines.Any(x => x.Used != 0)) throw new ConflictException("Consumed materials cannot be returned as unused.");
            supply.Status = supply.Status == ServiceSupplyStatus.RECEIVED ? ServiceSupplyStatus.RETURNED : ServiceSupplyStatus.CANCELLED;
            supply.ReturnedAt = clock.GetUtcNow(); supply.ReviewedById = actor; supply.ReviewNote = request.Note.Trim(); history = ServiceJobAction.SUPPLY_RETURNED;
        }
        else throw new BusinessRuleException("Unsupported supply action.");
        supply.Revision++; job.Revision++; History(job, actor, history, request.Note, clock.GetUtcNow());
        await WorkflowNotifications.AddForUserAsync(db, supply.TechnicianId, "Materials updated", $"Request #{requestId}: {supply.Status}", clock.GetUtcNow(), ct);
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return await SuppliesAsync(actor, jobId, ct);
    }
}
