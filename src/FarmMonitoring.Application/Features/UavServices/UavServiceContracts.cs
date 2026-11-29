using FarmMonitoring.Application.Common;
namespace FarmMonitoring.Application.Features.UavServices;

public sealed record UavServiceCreate(int FarmId,int? ZoneId,string Type,DateTimeOffset DesiredStartAt,DateTimeOffset DesiredEndAt,string? Notes);
public sealed record UavQuoteLine(string Kind,string Description,long AmountVnd);
public sealed record UavQuoteRequest(int ExpectedRevision,string Scope,int FlightMinutes,UavQuoteLine[] Lines,int OperatorId,int? CoveredContractId = null,string? CoverageReason = null);
public sealed record UavQuoteAcceptance(int ExpectedRevision,int QuoteVersion);
public sealed record UavPaymentRequest(int ExpectedRevision,int QuoteVersion,long AmountVnd,DateTimeOffset PaidAt,string? Reference,EvidenceImageData[]? Evidence);
public sealed record UavScheduleRequest(int ExpectedRevision,int QuoteVersion,int UavId,int? GatewayId,int? MissionId,DateTimeOffset StartAt,DateTimeOffset EndAt);
public sealed record UavFlightRequest(int ExpectedRevision,string Status,string Note);
public sealed record UavAcceptanceRequest(int ExpectedRevision,string Decision,string? Reason);
public sealed record UavOperator(int Id,string Name);
public sealed record UavServiceSummary(int Id,int FarmId,int? ZoneId,int RequestedById,string Type,int Revision,string Status,string FlightStatus,string UploadStatus,string AcceptanceStatus,DateTimeOffset DesiredStartAt,int? OperatorId,int? MissionId);
public sealed record UavQuoteView(int Version,string Scope,int FlightMinutes,UavQuoteLine[] Lines,long TotalVnd,DateTimeOffset CreatedAt,DateTimeOffset? AcceptedAt,bool Paid);
public sealed record UavVideoView(int Id,string Name,long Bytes,double DurationSeconds,DateTimeOffset UploadedAt,DateTimeOffset RetainUntil,bool Ready);
public sealed record UavHistoryView(string Action,int ActorId,DateTimeOffset At,string Note);
public sealed record UavServiceDetail(int Id,int FarmId,int? ZoneId,int RequestedById,string Type,int Revision,string Status,
    DateTimeOffset DesiredStartAt,DateTimeOffset DesiredEndAt,string Notes,int? OperatorId,int? ScheduledById,int? CoveredContractId,string? CoverageReason,
    int? MissionId,int? UavId,int? GatewayId,DateTimeOffset? StartAt,DateTimeOffset? EndAt,string FlightStatus,string? FlightNote,
    string UploadStatus,string AcceptanceStatus,string? AcceptanceReason,UavQuoteView? CurrentQuote,UavQuoteView[] Quotes,UavVideoView[] Videos,UavHistoryView[] History,string[] AllowedActions, FarmMonitoring.Application.Features.Missions.MissionDataTransfer? DataTransfer = null);
public sealed record StoredUavVideo(string Key,long Bytes,double DurationSeconds);
public sealed record UavPlayback(string Url,DateTimeOffset ExpiresAt);
