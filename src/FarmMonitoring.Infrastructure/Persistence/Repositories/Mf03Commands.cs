using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;
public sealed class Mf03Commands(AppDbContext db, TimeProvider clock) : IMf03Commands
{
    public async Task<Mf03CommandResult> RunAsync(int actor, string operation, string key, string hash,
        Func<Task<Mf03CommandResult>> execute, Func<string, Task<Mf03CommandResult>> replay, CancellationToken ct)
    {
        if (key.Length is < 8 or > 100 || key.Any(char.IsControl)) throw new FluentValidation.ValidationException("Idempotency-Key must contain 8 to 100 characters.");
        await using var tx = await WorkflowTransaction.BeginAsync(db, ct); await FlightReservation.LockAsync(db, ct);
        var roles = await db.UserRoles.Where(x => x.UserId == actor && x.User.IsActive).OrderBy(x => x.Role.Name).Select(x => x.Role.Name).ToArrayAsync(ct);
        if (roles.Length == 0) throw new AccessDeniedException("Active human account required.");
        var signature = string.Join(',', roles);
        var prior = await db.Set<Mf03CommandReceipt>().SingleOrDefaultAsync(x => x.ActorId == actor && x.Operation == operation && x.RequestKey == key, ct);
        if (prior is not null)
        {
            if (prior.PayloadHash != hash) throw new ConflictException("Idempotency key was already used for a different request.");
            if (prior.RoleSignature != signature) throw new AccessDeniedException("Account permissions changed since this command.");
            var result = await replay(prior.Reference); await tx.CommitAsync(ct); return result with { StatusCode = prior.StatusCode };
        }
        var response = await execute();
        if (response.StatusCode is < 200 or >= 300) return response;
        db.Set<Mf03CommandReceipt>().Add(new() { ActorId = actor, Operation = operation, RequestKey = key, PayloadHash = hash,
            Reference = response.Reference, RoleSignature = signature, StatusCode = response.StatusCode, CreatedAt = clock.GetUtcNow() });
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return response;
    }
}
