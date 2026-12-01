using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace FarmMonitoring.IntegrationTests;

[Collection("PostgreSQL Auth")]
public sealed class Mf03PlanSupplySchemaTests(ApiFactory factory)
{
    private static ServiceJob Job(Mf03Fixture f) => new() { RentalDeviceAssignmentId = f.AssignmentId,
        Status = ServiceJobStatus.UNASSIGNED, Type = ServiceJobType.REPAIR, CreatedAt = DateTimeOffset.UtcNow };
    private static ServicePlan Plan(Mf03Fixture f, int jobId, int version = 1) => new() {
        JobId = jobId, Version = version, OldAssignmentId = f.AssignmentId, TechnicianId = f.TechnicianAId,
        Note = "Inspect connector", CreatedAt = DateTimeOffset.UtcNow, Status = ServicePlanStatus.PROPOSED };
    private static ServiceSupplyRequest Supply(Mf03Fixture f, ServicePlan plan) => new() {
        JobId = plan.JobId, PlanId = plan.Id, TechnicianId = f.TechnicianAId, Note = "Required connector",
        CreatedAt = DateTimeOffset.UtcNow, Lines = [new() { PlanLineNumber = 1, Name = "Connector", Requested = 2 }] };
    private static async Task Reject(AppDbContext db, string code, string? constraint = null)
    {
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        var postgres = Assert.IsType<PostgresException>(error.InnerException);
        Assert.Equal(code, postgres.SqlState);
        if (constraint is not null) Assert.Equal(constraint, postgres.ConstraintName);
        db.ChangeTracker.Clear();
    }

    [Fact]
    public async Task New_version_preserves_quote_and_owner_decision_and_enforces_one_active_proposal()
    {
        var f = await Mf03Fixture.CreateAsync(factory);
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var job = Job(f); db.Add(job); await db.SaveChangesAsync();
        var original = Plan(f, job.Id);
        original.Status = ServicePlanStatus.EXECUTED; original.TotalVnd = 125000;
        original.PriceLinesJson = "[{\"kind\":\"LABOR\",\"name\":\"Inspection\",\"quantity\":1,\"unitPriceVnd\":125000}]";
        original.OwnerApprovedById = f.OwnerAId; original.OwnerApprovedAt = DateTimeOffset.UtcNow;
        db.Add(original); await db.SaveChangesAsync();
        db.ServicePlanDecisions.Add(new() { PlanId = original.Id, UserId = f.OwnerAId,
            Action = "OWNER_APPROVED", Note = "Agreed version 1", CreatedAt = DateTimeOffset.UtcNow });
        var next = Plan(f, job.Id, 2); next.SupersedesId = original.Id; db.Add(next); await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var saved = await db.ServicePlans.SingleAsync(x => x.Id == original.Id);
        Assert.True(System.Text.Json.Nodes.JsonNode.DeepEquals(
            System.Text.Json.Nodes.JsonNode.Parse(original.PriceLinesJson),
            System.Text.Json.Nodes.JsonNode.Parse(saved.PriceLinesJson)));
        Assert.Equal(125000m, saved.TotalVnd);
        Assert.Equal(f.OwnerAId, saved.OwnerApprovedById);
        Assert.Equal(original.Id, (await db.ServicePlanDecisions.SingleAsync(x => x.PlanId == original.Id)).PlanId);
        db.Add(Plan(f, job.Id, 3)); await Reject(db, PostgresErrorCodes.UniqueViolation);
        var duplicateVersion = Plan(f, job.Id, 2); duplicateVersion.Status = ServicePlanStatus.REJECTED;
        db.Add(duplicateVersion); await Reject(db, PostgresErrorCodes.UniqueViolation);
    }

    [Theory]
    [InlineData("version", "ck_service_plan_version")]
    [InlineData("price", "ck_service_plan_total")]
    [InlineData("type", "ck_service_plan_handling")]
    [InlineData("consent", "ck_service_plan_owner_decision")]
    public async Task Invalid_plan_fields_are_rejected(string invalid, string constraint)
    {
        var f = await Mf03Fixture.CreateAsync(factory);
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var job = Job(f); db.Add(job); await db.SaveChangesAsync(); var plan = Plan(f, job.Id);
        switch (invalid) { case "version": plan.Version = 0; break; case "price": plan.TotalVnd = -1; break;
            case "type": plan.HandlingType = "OTHER"; break; case "consent": plan.OwnerApprovedById = f.OwnerAId; break; }
        db.Add(plan); await Reject(db, PostgresErrorCodes.CheckViolation, constraint);
    }

    [Theory]
    [InlineData("supply")]
    [InlineData("report")]
    [InlineData("supersedes")]
    [InlineData("replacement")]
    public async Task Plan_references_cannot_cross_job_boundary(string resource)
    {
        var f = await Mf03Fixture.CreateAsync(factory);
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var first = Job(f); var second = Job(f); db.AddRange(first, second); await db.SaveChangesAsync();
        var plan = Plan(f, first.Id); db.Add(plan); await db.SaveChangesAsync();
        switch (resource)
        {
            case "supply": var supply = Supply(f, plan); supply.JobId = second.Id; db.Add(supply); break;
            case "report": db.Add(new ServiceReport { JobId = second.Id, PlanId = plan.Id, Revision = 1,
                TechnicianId = f.TechnicianAId, CreatedAt = DateTimeOffset.UtcNow }); break;
            case "supersedes": var next = Plan(f, second.Id); next.SupersedesId = plan.Id; db.Add(next); break;
            case "replacement":
                var old = await db.RentalDeviceAssignments.SingleAsync(x => x.Id == f.AssignmentId);
                var other = await db.RentalDeviceAssignments.SingleAsync(x => x.ContractId == old.ContractId && x.Id != old.Id);
                db.Add(new ServiceDeviceReplacement { JobId = second.Id, PlanId = plan.Id,
                    OldAssignmentId = old.Id, NewAssignmentId = other.Id, OldDeviceCode = old.Code, NewDeviceCode = other.Code,
                    TechnicianId = f.TechnicianAId, Note = "Cross-job fixture", CreatedAt = DateTimeOffset.UtcNow }); break;
        }
        await Reject(db, PostgresErrorCodes.ForeignKeyViolation);
    }

    [Theory]
    [InlineData(0, 0, 0, 0)]
    [InlineData(2, 3, 0, 0)]
    [InlineData(2, 1, 2, 0)]
    [InlineData(2, 2, 1, 2)]
    [InlineData(2, -1, 0, 0)]
    public async Task Supply_quantity_chain_is_enforced(int requested, int approved, int received, int used)
    {
        var f = await Mf03Fixture.CreateAsync(factory);
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var job = Job(f); db.Add(job); await db.SaveChangesAsync(); var plan = Plan(f, job.Id); db.Add(plan); await db.SaveChangesAsync();
        var supply = Supply(f, plan); var line = supply.Lines[0];
        line.Requested = requested; line.Approved = approved; line.Received = received; line.Used = used;
        db.Add(supply); await Reject(db, PostgresErrorCodes.CheckViolation, "ck_service_supply_lines");
    }

    [Fact]
    public async Task One_plan_cannot_record_two_replacements_even_with_distinct_device_pairs()
    {
        var f = await Mf03Fixture.CreateAsync(factory);
        var otherFixture = await Mf03Fixture.CreateAsync(factory);
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var job = Job(f); db.Add(job); await db.SaveChangesAsync();
        var plan = Plan(f, job.Id); db.Add(plan); await db.SaveChangesAsync();
        async Task<ServiceDeviceReplacement> Replacement(int assignmentId)
        {
            var old = await db.RentalDeviceAssignments.SingleAsync(x => x.Id == assignmentId);
            var next = await db.RentalDeviceAssignments.SingleAsync(x => x.ContractId == old.ContractId && x.Id != old.Id);
            return new() { JobId = job.Id, PlanId = plan.Id, OldAssignmentId = old.Id, NewAssignmentId = next.Id,
                OldDeviceCode = old.Code, NewDeviceCode = next.Code, TechnicianId = f.TechnicianAId,
                Note = "Schema-only uniqueness fixture, not a physical replacement", CreatedAt = DateTimeOffset.UtcNow };
        }
        // Different old/new IDs ensure this tests plan uniqueness rather than device uniqueness.
        db.Add(await Replacement(f.AssignmentId)); await db.SaveChangesAsync();
        db.Add(await Replacement(otherFixture.AssignmentId));
        await Reject(db, PostgresErrorCodes.UniqueViolation, "IX_service_device_replacements_plan_id");
    }

    [Fact]
    public async Task Supply_request_roundtrips_lines_and_rejects_duplicate_active_request()
    {
        var f = await Mf03Fixture.CreateAsync(factory);
        await using var scope = factory.Services.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var job = Job(f); db.Add(job); await db.SaveChangesAsync(); var plan = Plan(f, job.Id); db.Add(plan); await db.SaveChangesAsync();
        var supply = Supply(f, plan); supply.Status = ServiceSupplyStatus.RECEIVED;
        supply.ReviewedById = f.AdminId; supply.ReviewedAt = DateTimeOffset.UtcNow; supply.ReceivedAt = DateTimeOffset.UtcNow;
        supply.Lines[0].Approved = 2; supply.Lines[0].Received = 2; supply.Lines[0].Used = 1;
        db.Add(supply); await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var saved = await db.ServiceSupplyRequests.Include(x => x.Lines).SingleAsync(x => x.Id == supply.Id);
        Assert.Equal(f.AdminId, saved.ReviewedById); Assert.NotNull(saved.ReceivedAt);
        Assert.Equal(1, Assert.Single(saved.Lines).Used);
        db.Add(Supply(f, plan)); await Reject(db, PostgresErrorCodes.UniqueViolation);
        db.Add(new ServiceSupplyLine { RequestId = supply.Id, PlanLineNumber = 1, Name = "Duplicate", Requested = 1 });
        await Reject(db, PostgresErrorCodes.UniqueViolation);
    }
}
