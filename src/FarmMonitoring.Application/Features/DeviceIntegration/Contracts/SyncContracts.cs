using System.Text.Json;
using FluentValidation;

namespace FarmMonitoring.Application.Features.Sync;

public sealed record SyncRecordRequest(string? SensorNodeCode, string? ChannelCode, string? SourceRecordKey,
    JsonElement? Value, string? MeasuredAt, string? CollectedAt, string? QualityStatus,
    OfflineCollectionEvidence? OfflineEvidence = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? SensorInstanceCode = null);
public sealed record CollectionResultRequest(int SensorNodeId, string? Status, int AttemptNo, int RecordsReceived,
    DateTimeOffset? StartedAt, DateTimeOffset? FinishedAt, string? ErrorCode, string? ErrorMessage);
public sealed record UnresolvedRecordRequest(string? SensorNodeCode, string? SourceRecordKey, JsonElement? Payload,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? CollectedAt = null);
public sealed record SyncRequest(string BatchKey, int? MissionId, SyncRecordRequest?[] Records, CollectionResultRequest?[]? CollectionResults,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] UnresolvedRecordRequest?[]? UnresolvedRecords = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? PlanRevision = null);
public sealed record SyncRecordOutcome(int Index, string? SourceRecordKey, string Status, string? Error,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Disposition = null)
{
    public const string PendingTimeReview = "PENDING_TIME_REVIEW";
    public const string ExcludedAfterReview = "EXCLUDED_AFTER_REVIEW";
}
public sealed record CollectionOutcome(int Index, int? SensorNodeId, int? AttemptNo, string Status, string? Error);
public sealed record SyncResponse(string BatchKey, int Accepted, int Duplicates, int Rejected,
    IReadOnlyList<SyncRecordOutcome> Records, IReadOnlyList<CollectionOutcome> CollectionResults, IReadOnlyList<SyncRecordOutcome>? UnresolvedRecords = null);
public sealed class SyncValidator : AbstractValidator<SyncRequest>
{
    public SyncValidator()
    {
        RuleFor(x => x.BatchKey).NotEmpty().MaximumLength(150).Must(x => x is null || !x.Contains('\0')).WithMessage("Mã lô chứa ký tự không được hỗ trợ.");
        RuleFor(x => x.MissionId).GreaterThan(0);
        RuleFor(x => x.Records).NotNull().Must(x => x is null || x.Length <= 1000).WithMessage("Mỗi lô có tối đa 1.000 bản ghi.");
        RuleFor(x => x.UnresolvedRecords).Must(x => x is null || x.Length <= 100).WithMessage("Mỗi lô có tối đa 100 bản ghi chưa xử lý.");
        RuleFor(x => x.CollectionResults).Must(x => x is null || x.Length <= 1000).WithMessage("Mỗi lô có tối đa 1.000 kết quả thu thập.");
        RuleFor(x => x).Must(x => x.MissionId.HasValue || x.CollectionResults is null || x.CollectionResults.Length == 0)
            .WithMessage("Kết quả thu thập phải gắn với nhiệm vụ.");
    }
}
