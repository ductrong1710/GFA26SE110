namespace FarmMonitoring.Domain.Entities;

public sealed class User
{
    public ICollection<UserFarm> UserFarms { get; set; } = new List<UserFarm>();
    public ICollection<Notification> Notifications { get; set; } = new List<Notification>();
    public int Id { get; set; }
    public string Email { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public int PasswordVersion { get; set; }
    public string? PasswordResetHash { get; set; }
    public DateTimeOffset? PasswordResetExpiresAt { get; set; }
    public DateTimeOffset? PasswordResetRequestedAt { get; set; }
    public int? RecoveryCodeFailures { get; set; }
    public DateTimeOffset? RecoveryFailureWindowStartedAt { get; set; }
    public int RecoveryWindowFailures { get; set; }
    public string FullName { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public ICollection<UserRole> UserRoles { get; set; } = new List<UserRole>();
}
