namespace FarmMonitoring.Domain.Entities;
public sealed class Mf03CommandReceipt
{
    public int Id { get; set; }
    public int ActorId { get; set; }
    public string Operation { get; set; } = "";
    public string RequestKey { get; set; } = "";
    public string PayloadHash { get; set; } = "";
    public string Reference { get; set; } = "";
    public string RoleSignature { get; set; } = "";
    public int StatusCode { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
