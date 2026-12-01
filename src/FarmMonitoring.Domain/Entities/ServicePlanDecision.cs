namespace FarmMonitoring.Domain.Entities;
public sealed class ServicePlanDecision
{
    public int Id { get; set; }
    public int PlanId { get; set; }
    public int UserId { get; set; }
    public string Action { get; set; } = "";
    public string Note { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
}
