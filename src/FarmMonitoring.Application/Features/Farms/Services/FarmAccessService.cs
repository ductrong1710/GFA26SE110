using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;

namespace FarmMonitoring.Application.Features.Farms;

public sealed record FarmAccessScope(int UserId, bool IsAdministrator);
public enum FarmResource { Farm, Zone, SensorNode, SensorChannel, Mission, Alert }
public sealed record ResourceFarm(int? FarmId, int? OwnerId = null, bool RentalExpired = false, bool PendingExpansion = false);
public sealed record ResourceFarmReference(int Id, int? FarmId, bool RentalExpired = false, bool PendingExpansion = false);

public sealed class FarmAccessService(IFarmAccessRepository repository, IAuthRepository users, ICurrentUser current)
{
    public async Task<FarmAccessScope> GetScopeAsync(CancellationToken ct)
    {
        var id = current.UserId ?? throw new AuthException("Vui lòng đăng nhập.");
        var user = await users.GetUserByIdAsync(id, ct);
        if (user is not { IsActive: true }) throw new AccessDeniedException("Bạn không có quyền truy cập.");
        var roles = user.UserRoles.Select(x => x.Role.Name).ToArray();
        if (roles.Contains(RoleNames.FarmAdministrator)) return new(id, true);
        if (!roles.Any(x => x is RoleNames.FarmOwner)) throw new AccessDeniedException("Bạn không có quyền truy cập.");
        return new(id, false);
    }

    public Task EnsureFarmAccessAsync(int farmId, CancellationToken ct) => EnsureAsync(FarmResource.Farm, farmId, ct);

    public async Task EnsureAsync(FarmResource resource, int id, CancellationToken ct)
    {
        var scope = await GetScopeAsync(ct);
        var resolved = await repository.ResolveAsync(resource, id, ct) ?? throw new NotFoundException($"Không tìm thấy đối tượng {resource}.");
        if (resolved.PendingExpansion || !scope.IsAdministrator && (resolved.RentalExpired || resolved.OwnerId is int ownerId && ownerId != scope.UserId ||
            resolved.FarmId is not int farmId || !await repository.IsUserAssignedToFarmAsync(scope.UserId, farmId, ct)))
            throw AccessDeniedException.OutsideScope();
    }

    public async Task EnsureManyAsync(FarmResource resource, int[] ids, CancellationToken ct)
    {
        if (ids.Length == 0) return;
        var scope = await GetScopeAsync(ct);
        var resolved = await repository.ResolveManyAsync(resource, ids, ct);
        if (resolved.Length != ids.Distinct().Count()) throw new NotFoundException($"Không tìm thấy đối tượng đã chọn ({resource}).");
        if (resolved.Any(x => x.PendingExpansion)) throw AccessDeniedException.OutsideScope();
        if (scope.IsAdministrator) return;
        var allowed = (await repository.GetAccessibleFarmIdsAsync(scope, ct)).ToHashSet();
        if (resolved.Any(x => x.RentalExpired || x.FarmId is not int farm || !allowed.Contains(farm))) throw AccessDeniedException.OutsideScope();
    }

    public async Task CheckFilterAsync(FarmResource resource, int? id, CancellationToken ct)
    {
        if (id.HasValue) await EnsureAsync(resource, id.Value, ct);
    }

    public async Task EnsureHistoricalSensorReadAsync(FarmResource resource, int id, CancellationToken ct)
    {
        var scope = await GetScopeAsync(ct);
        if (scope.IsAdministrator || await repository.HasHistoricalSensorReadAccessAsync(scope.UserId, resource, id, ct)) return;
        await EnsureAsync(resource, id, ct);
    }

    public async Task<int[]> GetAccessibleFarmIdsAsync(CancellationToken ct) =>
        await repository.GetAccessibleFarmIdsAsync(await GetScopeAsync(ct), ct);

    public async Task EnsureAdministratorAsync(CancellationToken ct)
    {
        if (!(await GetScopeAsync(ct)).IsAdministrator) throw new AccessDeniedException("Cần quyền quản trị viên.");
    }
}
