using FluentValidation;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Interfaces;

namespace FarmMonitoring.Application.Features.TechnicalSupport;
public sealed class OperationsService(IOperationsRepository repository)
{
    public Task<object> CalendarAsync(int actor,DateTimeOffset from,DateTimeOffset to,int? tech,CancellationToken ct) => repository.CalendarAsync(actor,from,to,tech,ct);
    public Task<object> AvailableAsync(int actor,DateTimeOffset from,DateTimeOffset to,string? type,int? id,CancellationToken ct, DateTimeOffset? departureAt = null, DateTimeOffset? returnAt = null)
    {
        var interval = ServiceSchedulingInterval.Create(from, to, departureAt, returnAt);
        return repository.AvailableAsync(actor,interval.From,interval.To,type,id,ct);
    }
    public Task<object> DashboardAsync(int actor,DateTimeOffset from,DateTimeOffset to,CancellationToken ct) => repository.DashboardAsync(actor,from,to,ct);
    public Task<object> LeadsAsync(int actor,DateTimeOffset from,DateTimeOffset to,PageQuery query,CancellationToken ct) => repository.LeadsAsync(actor,from,to,query,ct);
    public Task<object> DeviceHistoryAsync(int actor,string code,PageQuery query,CancellationToken ct) => repository.DeviceHistoryAsync(actor,code,query,ct);
    public Task<object> InstalledAsync(int actor,string type,int id,PageQuery query,CancellationToken ct) => repository.InstalledAsync(actor,type,id,query,ct);
    public Task<object> PlansAsync(int actor,int job,CancellationToken ct) => repository.PlansAsync(actor,job,ct);
    public Task<object> ProposeAsync(int actor,int job,ProposeServicePlan request,CancellationToken ct) { new ProposeServicePlanValidator().ValidateAndThrow(request); return repository.ProposeAsync(actor,job,request,ct); }
    public Task<object> ReviewAsync(int actor,int id,ReviewServicePlan request,CancellationToken ct) { new ReviewServicePlanValidator().ValidateAndThrow(request); return repository.ReviewAsync(actor,id,request,ct); }
    public Task<object> ExecuteAsync(int actor,int id,ExecuteServicePlan request,CancellationToken ct) { new ExecuteServicePlanValidator().ValidateAndThrow(request); return repository.ExecuteAsync(actor,id,request,ct); }
    public Task<object> OwnerDecisionAsync(int actor, int planId, OwnerPlanDecision request, CancellationToken ct)
    {
        new OwnerPlanDecisionValidator().ValidateAndThrow(request);
        return repository.OwnerDecisionAsync(actor, planId, request, ct);
    }
    public Task<object> SuppliesAsync(int actor, int jobId, CancellationToken ct) => repository.SuppliesAsync(actor, jobId, ct);
    public Task<object> RequestSupplyAsync(int actor, int jobId, SupplyRequest request, CancellationToken ct)
    { new SupplyRequestValidator().ValidateAndThrow(request); return repository.RequestSupplyAsync(actor, jobId, request, ct); }
    public Task<object> DecideSupplyAsync(int actor, int jobId, int requestId, string action, SupplyDecision request, CancellationToken ct)
    { new SupplyDecisionValidator().ValidateAndThrow(request); return repository.DecideSupplyAsync(actor, jobId, requestId, action, request, ct); }
    public Task<object> ReschedulesAsync(int actor, string resource, int id, CancellationToken ct) => repository.ReschedulesAsync(actor, resource, id, ct);
    public Task<object> RequestRescheduleAsync(int actor, string resource, int id, JobRescheduleRequestDto request, CancellationToken ct)
    { new JobRescheduleRequestValidator().ValidateAndThrow(request); return repository.RequestRescheduleAsync(actor, resource, id, request, ct); }
    public Task<object> SuggestRescheduleAsync(int actor, string resource, int id, int requestId, CancellationToken ct) => repository.SuggestRescheduleAsync(actor, resource, id, requestId, ct);
    public Task<object> ReviewRescheduleAsync(int actor, string resource, int id, int requestId, JobRescheduleReview request, CancellationToken ct)
    { new JobRescheduleReviewValidator().ValidateAndThrow(request); return repository.ReviewRescheduleAsync(actor, resource, id, requestId, request, ct); }
}
