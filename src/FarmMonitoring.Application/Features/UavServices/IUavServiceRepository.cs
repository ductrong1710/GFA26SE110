using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.UavServices;
using FarmMonitoring.Domain.Entities;
namespace FarmMonitoring.Application.Interfaces;

public enum UavServiceAccess { Read, Admin, Owner, Operator }
public interface IUavServiceRepository
{
    Task<int> CreateAsync(int actor,UavServiceRequest row,CancellationToken ct);
    Task<PagedResult<UavServiceSummary>> ListAsync(int actor,PageQuery query,CancellationToken ct);
    Task<UavServiceDetail> GetAsync(int actor,int id,DateTimeOffset now,CancellationToken ct);
    Task<T> WithAsync<T>(int actor,int id,UavServiceAccess access,Func<UavServiceRequest,Task<T>> change,CancellationToken ct);
    Task ValidateOperatorAsync(int actor,CancellationToken ct);
    Task ValidateCoverageAsync(int contractId,UavServiceRequest row,DateTimeOffset end,CancellationToken ct);
    Task<UavOperator[]> OperatorsAsync(int actor,CancellationToken ct);
}
public interface IUavVideoStorage
{
    Task<StoredUavVideo> SaveAsync(Stream input,long declaredBytes,CancellationToken ct);
    Stream Open(string key);
    void Delete(string key);
    int RetentionDays { get; }
}
