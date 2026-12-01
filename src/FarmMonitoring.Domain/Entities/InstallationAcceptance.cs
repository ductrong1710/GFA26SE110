namespace FarmMonitoring.Domain.Entities;

public enum InstallationAcceptanceOutcome { Open, Accepted, Disputed }
public enum InstallationAcceptanceResolution { Remote, OnSite }

public sealed class InstallationAcceptance
{
    public int Id { get; set; }
    public int JobId { get; set; }
    public InstallationJob Job { get; set; } = null!;
    public int ReportId { get; set; }
    public InstallationReport Report { get; set; } = null!;
    public int ReportRevision { get; set; }
    public DateTimeOffset OpenedAt { get; set; }
    public InstallationAcceptanceOutcome Outcome { get; set; }
    public int? DecidedById { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public string? ConfirmationText { get; set; }
    public string? CustomerNote { get; set; }
    public bool OtherIssue { get; set; }
    public int[] AffectedSerialIds { get; set; } = [];
    public string? ImagesJson { get; set; }
    public InstallationAcceptanceResolution? Resolution { get; set; }
    public int? ResolvedById { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
    public string? ResolutionNote { get; set; }
}
