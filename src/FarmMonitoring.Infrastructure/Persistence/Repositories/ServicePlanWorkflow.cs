using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.TechnicalSupport;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;
public sealed partial class OperationsRepository
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { PropertyNameCaseInsensitive = true };
    private static PlanPriceSnapshot[] Prices(ServicePlan p) => JsonSerializer.Deserialize<PlanPriceSnapshot[]>(p.PriceLinesJson, Json) ?? [];
    private static void Note(string note) { if (string.IsNullOrWhiteSpace(note) || note.Length > 2000) throw new ValidationException("A note up to 2000 characters is required."); }
    private async Task Writable(ServiceJob job, CancellationToken ct)
    {
        if (job.Status is not (ServiceJobStatus.IN_PROGRESS or ServiceJobStatus.REWORK)) throw new ConflictException("Start accepted work before continuing.");
        if (await db.JobRescheduleRequests.AnyAsync(x => x.ServiceJobId == job.Id && x.Status == JobRescheduleStatus.PENDING, ct)) throw new ConflictException("Return visit awaits administrator review.");
    }
    private async Task Owner(int actor, ServiceJob job, CancellationToken ct)
    {
        if (!(await Roles(actor, ct)).Contains(RoleNames.FarmOwner) || !await db.RentalDeviceAssignments.AnyAsync(x => x.Id == job.RentalDeviceAssignmentId && x.Contract.OwnerId == actor && FarmAccessQuery.AssignedFarmIds(db, actor).Contains(x.Contract.FarmId), ct))
            throw new AccessDeniedException("Current linked Farm Owner required.");
    }
    private async Task NotifyOwner(ServiceJob job, string message, CancellationToken ct)
    {
        var rental = await db.RentalDeviceAssignments.Include(x => x.Contract).SingleAsync(x => x.Id == job.RentalDeviceAssignmentId, ct);
        if (await FarmAccessQuery.AssignedFarmIds(db, rental.Contract.OwnerId).ContainsAsync(rental.Contract.FarmId, ct))
            await WorkflowNotifications.AddForUserAsync(db, rental.Contract.OwnerId, "Service job update", message, clock.GetUtcNow(), ct);
    }
    private void Decision(ServicePlan plan, int actor, string action, string note) => db.ServicePlanDecisions.Add(new() { PlanId = plan.Id, UserId = actor, Action = action, Note = note.Trim(), CreatedAt = clock.GetUtcNow() });
    public async Task<object> PlansAsync(int actor, int jobId, CancellationToken ct)
    {
        await Job(actor, jobId, false, ct);
        return await db.ServicePlans.AsNoTracking().Where(x => x.JobId == jobId).OrderByDescending(x => x.Version)
            .Select(x => new { x.Id, x.JobId, x.Version, x.HandlingType, x.SupersedesId, Status = x.Status.ToString(), x.Note, Diagnosis = x.Note, x.ReviewNote, x.TechnicianId, x.ReviewerId, x.CreatedAt, x.ReviewedAt,
                x.SensorNodeId, x.UavId, x.GatewayId, x.TotalVnd, x.PriceLinesJson, x.EvidenceJson, x.WarrantyEvidenceJson, x.ContractSnapshotJson, x.OwnerApprovedById, x.OwnerApprovedAt, x.ExecutedAt,
                Decisions = db.ServicePlanDecisions.Where(d => d.PlanId == x.Id).OrderBy(d => d.Id).Select(d => new { d.Id, d.UserId, d.Action, d.Note, d.CreatedAt }).ToArray() }).ToArrayAsync(ct);
    }
    private async Task<List<PlanPriceSnapshot>> PriceLines(PlanPriceLine[] lines, bool admin, CancellationToken ct)
    {
        if (lines.Length > 100) throw new ValidationException("At most 100 quote lines.");
        var prices = new List<PlanPriceSnapshot>();
        foreach (var line in lines)
        {
            if (line is null || line.Quantity is < 1 or > 1000 || string.IsNullOrWhiteSpace(line.Reason) || line.Reason.Length > 1000 || line.Kind is not ("DEVICE" or "COMPONENT" or "LABOR" or "TRAVEL")) throw new ValidationException("Invalid quote line.");
            if (line.Warranty && !admin) throw new AccessDeniedException("Only Admin may determine warranty coverage.");
            if (line.PublicContentId < 0) throw new ValidationException("Catalog ID cannot be negative.");
            var catalog = line.PublicContentId > 0 ? await db.PublicContent.AsNoTracking().SingleOrDefaultAsync(x => x.Id == line.PublicContentId && x.Published, ct) : null;
            if (line.PublicContentId > 0 && catalog is null) throw new BusinessRuleException("Published catalog entry required.");
            if (!admin && catalog is not null && catalog.ReplacementPriceVnd is null)
                throw new BusinessRuleException("Catalog price is missing; propose an unpriced manual line for Admin review.");
            var name = line.Name ?? catalog?.Title;
            if (admin && line.UnitPriceVnd is null && catalog?.ReplacementPriceVnd is null)
                throw new ValidationException("Admin must specify a price when no catalog price exists.");
            var unit = admin ? line.UnitPriceVnd ?? catalog!.ReplacementPriceVnd!.Value : catalog?.ReplacementPriceVnd ?? 0;
            if (string.IsNullOrWhiteSpace(name) || name.Length > 200 || unit < 0 || unit >= 10000000000000m || decimal.Round(unit, 2) != unit) throw new ValidationException("Valid line name and nonnegative price with at most two decimals required.");
            prices.Add(new(line.PublicContentId, catalog?.Revision ?? 0, name.Trim(), line.Quantity, unit, admin && line.Warranty, line.Reason.Trim(), line.Kind));
        }
        if (prices.Sum(x => x.TotalVnd) >= 10000000000000000m) throw new ValidationException("Quote exceeds supported amount.");
        return prices;
    }
    public async Task<object> ProposeAsync(int actor, int jobId, ProposeServicePlan request, CancellationToken ct)
    {
        Note(request.Note);
        if (request.Lines is null || request.HandlingType is not ("MAINTENANCE" or "REPAIR" or "REPLACEMENT")) throw new ValidationException("Choose a handling type and quote lines.");
        var targets = new[] { request.SensorNodeId, request.UavId, request.GatewayId }.Count(x => x.HasValue);
        if (targets > 1 || (request.HandlingType == "REPLACEMENT") != (targets == 1)) throw new ValidationException("Replacement requires exactly one device; repair/maintenance keeps the current device.");
        await using var tx = await WorkflowTransaction.BeginAsync(db, ct); await FlightReservation.LockAsync(db, ct);
        var job = await Job(actor, jobId, true, ct); Revision(job, request.ExpectedRevision); await Writable(job, ct);
        if (!(await Roles(actor, ct)).Contains(RoleNames.Technician) || job.TechnicianId != actor) throw new AccessDeniedException("Assigned technician required.");
        var active = await db.ServicePlans.SingleOrDefaultAsync(x => x.JobId == jobId && (x.Status == ServicePlanStatus.PROPOSED || x.Status == ServicePlanStatus.AWAITING_OWNER || x.Status == ServicePlanStatus.APPROVED), ct);
        if (active is null && request.SupersedesId.HasValue)
            throw new ConflictException("There is no current unexecuted plan matching supersedesId.");
        if (active is not null)
        {
            if (request.SupersedesId != active.Id) throw new ConflictException("Specify the current plan to replace it.");
            if (await db.ServiceSupplyRequests.AnyAsync(x => x.PlanId == active.Id && x.Status == ServiceSupplyStatus.RECEIVED, ct)) throw new ConflictException("Return received materials before revising the plan.");
            foreach (var supply in await db.ServiceSupplyRequests.Where(x => x.PlanId == active.Id && (x.Status == ServiceSupplyStatus.REQUESTED || x.Status == ServiceSupplyStatus.APPROVED)).ToArrayAsync(ct)) { supply.Status = ServiceSupplyStatus.CANCELLED; supply.Revision++; }
            active.Status = ServicePlanStatus.SUPERSEDED; Decision(active, actor, "SUPERSEDED", request.Note);
            await db.SaveChangesAsync(ct);
        }
        var oldId = await db.ServiceDeviceReplacements.Where(x => x.JobId == jobId).OrderByDescending(x => x.Id).Select(x => (int?)x.NewAssignmentId).FirstOrDefaultAsync(ct) ?? job.RentalDeviceAssignmentId;
        var old = await db.RentalDeviceAssignments.Include(x => x.Contract).SingleAsync(x => x.Id == oldId, ct);
        if (old.ReturnedAt != null || old.Contract.Status == RentalStatus.ENDED) throw new ConflictException("Equipment is no longer assigned.");
        if (targets == 1 && (old.SensorNodeId.HasValue != request.SensorNodeId.HasValue || old.UavId.HasValue != request.UavId.HasValue || old.GatewayId.HasValue != request.GatewayId.HasValue)) throw new BusinessRuleException("Replacement must use the same device type.");
        if (targets == 1 && !await new ServiceReplacementRepository(db).TargetAvailableAsync(jobId,
            new ServicePlan { Id = active?.Id ?? 0, SensorNodeId = request.SensorNodeId, UavId = request.UavId, GatewayId = request.GatewayId }, ct))
            throw new ConflictException("Choose an available replacement device in the correct farm scope.");
        var lines = await PriceLines(request.Lines, false, ct);
        var plan = new ServicePlan { JobId = jobId, Version = (await db.ServicePlans.Where(x => x.JobId == jobId).MaxAsync(x => (int?)x.Version, ct) ?? 0) + 1,
            HandlingType = request.HandlingType, SupersedesId = active?.Id, OldAssignmentId = oldId, TechnicianId = actor, Note = request.Note.Trim(),
            SensorNodeId = request.SensorNodeId, UavId = request.UavId, GatewayId = request.GatewayId, CreatedAt = clock.GetUtcNow(), PriceLinesJson = JsonSerializer.Serialize(lines, Json), TotalVnd = lines.Sum(x => x.TotalVnd),
            ContractSnapshotJson = JsonSerializer.Serialize(new { old.ContractId, old.Contract.FarmId, old.Contract.OwnerId, old.Contract.StartAt, old.Contract.EndAt, Status = old.Contract.Status.ToString(), old.Code }, Json) };
        db.ServicePlans.Add(plan); job.Revision++; History(job, actor, ServiceJobAction.PLAN_PROPOSED, plan.Note, clock.GetUtcNow());
        await WorkflowNotifications.AddForRoleAsync(db, RoleNames.FarmAdministrator, "Service plan awaiting review", $"Job #{jobId}", clock.GetUtcNow(), ct);
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return await PlansAsync(actor, jobId, ct);
    }
    public async Task<object> ReviewAsync(int actor, int planId, ReviewServicePlan request, CancellationToken ct)
    {
        Note(request.Note); await using var tx = await WorkflowTransaction.BeginAsync(db, ct); await FlightReservation.LockAsync(db, ct); await Admin(actor, ct);
        var plan = await db.ServicePlans.SingleOrDefaultAsync(x => x.Id == planId, ct) ?? throw new NotFoundException("Plan not found.");
        var job = await Job(actor, plan.JobId, true, ct); Revision(job, request.ExpectedRevision); await Writable(job, ct);
        if (plan.Status != ServicePlanStatus.PROPOSED) throw new ConflictException("Review only the current proposed version.");
        if (request.Approve)
        {
            if (request.Lines is null && Prices(plan).Any(x => x.PublicContentId <= 0))
                throw new ValidationException("Explicit Admin prices are required for lines without catalog pricing.");
            // Omitting lines confirms the captured proposal, without re-reading a changed catalog.
            var lines = request.Lines is null ? Prices(plan).ToList() : await PriceLines(request.Lines, true, ct);
            if (lines.Any(x => x.Warranty)) PaperEvidence.Required(request.WarrantyEvidence, "warranty basis");
            EvidenceImages.Decode(request.WarrantyEvidence);
            plan.PriceLinesJson = JsonSerializer.Serialize(lines, Json); plan.TotalVnd = lines.Sum(x => x.TotalVnd);
            plan.WarrantyEvidenceJson = JsonSerializer.Serialize(request.WarrantyEvidence ?? [], Json);
            plan.Status = plan.TotalVnd > 0 ? ServicePlanStatus.AWAITING_OWNER : ServicePlanStatus.APPROVED;
        }
        else plan.Status = ServicePlanStatus.REJECTED;
        plan.ReviewerId = actor; plan.ReviewedAt = clock.GetUtcNow(); plan.ReviewNote = request.Note.Trim(); job.Revision++;
        Decision(plan, actor, request.Approve ? "ADMIN_APPROVED" : "ADMIN_REJECTED", request.Note);
        History(job, actor, request.Approve ? ServiceJobAction.PLAN_APPROVED : ServiceJobAction.PLAN_REJECTED, request.Note, clock.GetUtcNow());
        await NotifyOwner(job, $"Plan #{planId}: {plan.Status}; total {plan.TotalVnd} VND.", ct);
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return await PlansAsync(actor, job.Id, ct);
    }
    public async Task<object> OwnerDecisionAsync(int actor, int planId, OwnerPlanDecision request, CancellationToken ct)
    {
        Note(request.Note); await using var tx = await WorkflowTransaction.BeginAsync(db, ct); await FlightReservation.LockAsync(db, ct);
        var plan = await db.ServicePlans.SingleOrDefaultAsync(x => x.Id == planId, ct) ?? throw new NotFoundException("Plan not found.");
        var job = await db.ServiceJobs.FromSqlInterpolated($"SELECT * FROM service_jobs WHERE id={plan.JobId} FOR UPDATE").SingleAsync(ct);
        await Owner(actor, job, ct); Revision(job, request.ExpectedRevision); await Writable(job, ct);
        if (plan.Status != ServicePlanStatus.AWAITING_OWNER || plan.TotalVnd <= 0 || plan.ReviewerId is null || plan.ReviewedAt is null)
            throw new ConflictException("Only an Admin-reviewed charge awaiting your decision can be confirmed.");
        plan.Status = request.Approve ? ServicePlanStatus.APPROVED : ServicePlanStatus.REJECTED;
        if (request.Approve) { plan.OwnerApprovedAt = clock.GetUtcNow(); plan.OwnerApprovedById = actor; }
        Decision(plan, actor, request.Approve ? "OWNER_APPROVED" : "OWNER_REJECTED", request.Note);
        History(job, actor, request.Approve ? ServiceJobAction.OWNER_QUOTE_APPROVED : ServiceJobAction.OWNER_QUOTE_REJECTED, request.Note, clock.GetUtcNow()); job.Revision++;
        await WorkflowNotifications.AddForRoleAsync(db, RoleNames.FarmAdministrator, "Owner quote decision", $"Plan #{planId}: {plan.Status}", clock.GetUtcNow(), ct);
        if (job.TechnicianId is int technician) await WorkflowNotifications.AddForUserAsync(db, technician, "Owner quote decision", $"Plan #{planId}: {plan.Status}", clock.GetUtcNow(), ct);
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return await PlansAsync(actor, job.Id, ct);
    }
    public async Task<object> ExecuteAsync(int actor, int planId, ExecuteServicePlan request, CancellationToken ct)
    {
        PaperEvidence.Required(request.SignedAgreement, "service agreement");
        await using var tx = await WorkflowTransaction.BeginAsync(db, ct); await FlightReservation.LockAsync(db, ct);
        var plan = await db.ServicePlans.SingleOrDefaultAsync(x => x.Id == planId, ct) ?? throw new NotFoundException("Plan not found.");
        var job = await Job(actor, plan.JobId, true, ct); Revision(job, request.ExpectedRevision); await Writable(job, ct);
        if (!(await Roles(actor, ct)).Contains(RoleNames.Technician) || job.TechnicianId != actor) throw new AccessDeniedException("Assigned technician required.");
        if (!await db.ServiceJobAssignments.AnyAsync(x => x.JobId == job.Id && x.TechnicianId == actor && x.IsCurrent &&
            (x.Decision == ServiceAssignmentDecision.ACCEPTED || x.Decision == ServiceAssignmentDecision.LEGACY && x.IsLegacyImport), ct))
            throw new ConflictException("The current technician must accept the assignment before executing work.");
        if (plan.Status != ServicePlanStatus.APPROVED || plan.ReviewerId is null || plan.ReviewedAt is null ||
            plan.ExecutedAt is not null || plan.TotalVnd > 0 && plan.OwnerApprovedAt is null)
            throw new ConflictException("Admin review and owner consent for charges are required.");
        if (await db.ServicePlans.AnyAsync(x => x.JobId == job.Id && x.Version > plan.Version, ct))
            throw new ConflictException("Execute only the latest plan version.");
        if (plan.TotalVnd > 0)
        {
            var consentingOwner = plan.OwnerApprovedById ?? 0;
            var farms = FarmAccessQuery.AssignedFarmIds(db, consentingOwner);
            if (!await db.RentalDeviceAssignments.AnyAsync(x => x.Id == job.RentalDeviceAssignmentId &&
                x.Contract.OwnerId == consentingOwner && farms.Contains(x.Contract.FarmId) &&
                db.UserRoles.Any(r => r.UserId == consentingOwner && r.User.IsActive && r.Role.Name == RoleNames.FarmOwner), ct))
                throw new ConflictException("The charge requires consent from the current linked active Owner.");
        }
        var needsSupply = plan.HandlingType == "REPLACEMENT" || Prices(plan).Any(x => x.Kind is "DEVICE" or "COMPONENT");
        var supply = await db.ServiceSupplyRequests.Include(x => x.Lines).SingleOrDefaultAsync(x => x.PlanId == planId && x.Status == ServiceSupplyStatus.RECEIVED, ct);
        if (needsSupply && (supply is null || supply.TechnicianId != actor)) throw new ConflictException("Receive approved materials first.");
        if (supply is not null)
        {
            var expected = Prices(plan).Select((p, i) => new { Price = p, Number = i + 1 })
                .Where(x => x.Price.Kind is "DEVICE" or "COMPONENT").ToDictionary(x => x.Number, x => x.Price.Quantity);
            if (plan.HandlingType == "REPLACEMENT") expected.Add(0, 1);
            if (supply.TechnicianId != actor || supply.Revision == int.MaxValue || supply.ReviewedById is null || supply.ReviewedAt is null ||
                supply.ReceivedAt is null || supply.Lines.Count != expected.Count ||
                supply.Lines.Any(x => !expected.TryGetValue(x.PlanLineNumber, out var quantity) || x.Requested != quantity ||
                    x.Approved != quantity || x.Received != quantity || x.Used != 0))
                throw new ConflictException("Received materials must match the approved plan and be unused.");
        }
        if (plan.HandlingType == "REPLACEMENT") { PaperEvidence.Required(request.OldDeviceImages, "old serial"); PaperEvidence.Required(request.NewDeviceImages, "new serial"); }
        plan.Status = ServicePlanStatus.EXECUTED; plan.ExecutedAt = clock.GetUtcNow(); plan.TechnicianId = actor; plan.EvidenceJson = JsonSerializer.Serialize(request, Json); job.Revision++;
        await db.SaveChangesAsync(ct);
        if (plan.HandlingType == "REPLACEMENT") await new ServiceReplacementRepository(db).ApplyPendingAsync(job.Id, actor, clock.GetUtcNow(), ct, plan.Id);
        if (supply is not null) { supply.Status = ServiceSupplyStatus.CONSUMED; supply.Revision++; foreach (var line in supply.Lines) line.Used = line.Received; }
        History(job, actor, ServiceJobAction.PLAN_EXECUTED, $"Executed plan #{planId}, version {plan.Version}.", clock.GetUtcNow());
        await NotifyOwner(job, $"Service work recorded for job #{job.Id}.", ct);
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return await PlansAsync(actor, job.Id, ct);
    }
}
