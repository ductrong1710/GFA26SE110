using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;
// Allows a workflow command to own the transaction while existing use cases join it.
internal sealed class WorkflowTransaction(IDbContextTransaction? owned) : IAsyncDisposable
{
    public static async Task<WorkflowTransaction> BeginAsync(AppDbContext db, CancellationToken ct) =>
        new(db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null);
    public Task CommitAsync(CancellationToken ct) => owned?.CommitAsync(ct) ?? Task.CompletedTask;
    public ValueTask DisposeAsync() => owned?.DisposeAsync() ?? ValueTask.CompletedTask;
}
