using System.Globalization;
using System.Text.Json;
using System.Security.Cryptography;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Entities;
using FluentValidation;

namespace FarmMonitoring.Application.Features.Consultations;

public sealed class SiteVisitService(ISiteVisitRepository repository, ICurrentUser current, TimeProvider clock, SiteVisitPricing pricing, IPayOsClient payOs,
    ISiteVisitRoutingClient routing, SiteVisitLeadTimePolicy leadTime, ISiteVisitMapResolver maps, ISiteVisitRouteQuotes quotes, ITravelFeePolicies policies)
{
    private static readonly JsonSerializerOptions RouteJson = new(JsonSerializerDefaults.Web);
    private int Actor => current.UserId ?? throw new AuthException("Vui lòng đăng nhập.");

    public async Task<SiteVisitState> GetAsync(int id, CancellationToken ct)
    {
        var offices = await OfficesAsync(ct);
        var tariff = await policies.CurrentAsync(ct);
        return await repository.WithVisitAsync(id, Actor, VisitAccess.Reader, false,
            (lead, revisions, admin) => State(lead, revisions, admin, offices, tariff), ct);
    }

    public Task<IReadOnlyList<SiteVisitOffice>> ListOfficesAsync(CancellationToken ct) => repository.ListOfficesAsync(ct);

    public Task<SiteVisitOffice> AddOfficeAsync(CreateSiteVisitOfficeRequest request, CancellationToken ct) =>
        SaveOfficeAsync(null, request, ct);

    public async Task<SiteVisitOffice> SaveOfficeAsync(int? id, CreateSiteVisitOfficeRequest request, CancellationToken ct)
    {
        var name = Required(request.Name, 120, "Tên trụ sở");
        var map = await maps.ResolveAsync(request.MapsUrl, ct);
        if (map.Destination is not { IsValid: true } coordinates)
            throw new ValidationException("Hãy sử dụng liên kết Google Maps có điểm ghim tại trụ sở.");
        return await repository.SaveOfficeAsync(Actor, id, name, map.Url, coordinates, ct);
    }

    private async Task<IReadOnlyList<SiteVisitOffice>> OfficesAsync(CancellationToken ct)
    {
        var offices = await repository.ListOfficesAsync(ct);
        return offices.Count > 0 ? offices : pricing.Offices;
    }

    public async Task<SiteVisitFeePreview> PreviewAsync(int id, SiteVisitPreviewRequest request, CancellationToken ct)
    {
        var offices = await OfficesAsync(ct);
        if (request.Destination is not null || request.BaseQuoteId is not null || request.Adjustment is not null)
            return await PreviewConfirmedRouteAsync(id, request, offices, ct);
        if (leadTime.Enabled)
        {
            await repository.WithVisitAsync(id, Actor, VisitAccess.Engineer, false, (lead, _, _) =>
            {
                RequireSiteVisitSelection(lead, null);
                return true;
            }, ct);
            var office = offices.SingleOrDefault(x => x.Code == request.OfficeCode);
            return await RouteQuoteAsync(office, await maps.ResolveAsync(request.MapsUrl, ct), ct);
        }
        var tariff = await policies.CurrentAsync(ct);
        return await repository.WithVisitAsync(id, Actor, VisitAccess.Reader, false, (lead, _, _) =>
        {
            RequireSiteVisitSelection(lead, null);
            return pricing.Preview(request.OfficeCode, request.DistanceKm, offices, tariff) with { CalculatedAt = clock.GetUtcNow() };
        }, ct);
    }

    private async Task<SiteVisitFeePreview> PreviewConfirmedRouteAsync(int id, SiteVisitPreviewRequest request,
        IReadOnlyList<SiteVisitOffice> offices, CancellationToken ct)
    {
        var (revision, processingVersion) = await repository.WithVisitAsync(id, Actor, VisitAccess.Engineer, false,
            (lead, revisions, _) =>
            {
                RequireSiteVisitSelection(lead, null);
                if (lead.Status != ConsultationStatus.IN_PROGRESS)
                    throw new ConflictException("Hồ sơ không còn ở trạng thái xử lý.");
                return (revisions.LastOrDefault()?.Revision ?? 0, lead.ProcessingVersion);
            }, ct);
        var office = offices.SingleOrDefault(x => x.Code == request.OfficeCode);
        if (office?.Coordinates is not { IsValid: true } origin || request.Destination is not { IsValid: true } destination)
            throw new ValidationException("Hãy xác nhận tọa độ trụ sở và vị trí vườn.");
        if (origin == destination) throw new ValidationException("Điểm xuất phát và điểm đến phải khác nhau.");

        SiteVisitRoute? systemRoute;
        decimal? cachedReturnSeconds = null;
        var calculatedAt = clock.GetUtcNow();
        if (request.BaseQuoteId is Guid baseId)
        {
            var existing = RequireQuote(baseId, id, revision, processingVersion, office, destination);
            systemRoute = existing.Preview.Route?.SystemRoute;
            cachedReturnSeconds = existing.Preview.Route?.ReturnDurationSeconds;
            calculatedAt = existing.Preview.Route?.CalculatedAt ?? calculatedAt;
        }
        else
        {
            if (request.Adjustment is not null)
                throw new ConflictException("Hãy lấy kết quả định tuyến trước khi nhập tham khảo.");
            try { systemRoute = await routing.FindAsync(origin, destination, ct); }
            catch (BusinessRuleException ex)
            {
                var unavailable = new SiteVisitFeePreview(office.Code, office.Label, 0, "ROUTE_UNAVAILABLE",
                    null, null, office.MapsUrl, RouteError: ex.Message);
                return unavailable with { QuoteId = quotes.Store(new(id, Actor, revision, processingVersion, office, destination, unavailable)) };
            }
        }

        var adjustment = request.Adjustment;
        if (adjustment is not null)
        {
            if (adjustment.DistanceKm is null && adjustment.DurationSeconds is null)
                throw new ValidationException("Hãy nhập khoảng cách hoặc thời gian cần điều chỉnh.");
            if (adjustment.DistanceKm is decimal manualKm) SiteVisitPricing.ValidateDistance(manualKm);
            if (adjustment.DurationSeconds is decimal manualSeconds && (manualSeconds <= 0 || manualSeconds > 604800))
                throw new ValidationException("Thời gian tham khảo phải lớn hơn 0 và không quá 7 ngày.");
            if (adjustment.Source is not ("GOOGLE_MAPS" or "CUSTOMER" or "OTHER"))
                throw new ValidationException("Hãy chọn nguồn tham khảo.");
            adjustment = adjustment with { Reason = Required(adjustment.Reason, 1000, "lý do điều chỉnh") };
        }
        var meters = adjustment?.DistanceKm * 1000m ?? systemRoute?.DistanceMeters
            ?? throw new ValidationException("Hãy nhập khoảng cách tham khảo.");
        var seconds = adjustment?.DurationSeconds ?? systemRoute?.DurationSeconds
            ?? throw new ValidationException("Hãy nhập thời gian tham khảo.");
        decimal returnSeconds;
        try { returnSeconds = cachedReturnSeconds ?? (await routing.FindAsync(destination, origin, ct)).DurationSeconds; }
        catch (BusinessRuleException)
        {
            throw InvalidReturnRoute();
        }
        if (returnSeconds <= 0)
            throw InvalidReturnRoute();
        var tariff = await policies.CurrentAsync(ct);
        var snapshot = new SiteVisitRouteSnapshot(origin, destination, systemRoute, meters, seconds, adjustment,
            systemRoute is null ? null : SiteVisitPricing.CalculateRoadFee(systemRoute.DistanceMeters, tariff), calculatedAt, returnSeconds);
        var preview = new SiteVisitFeePreview(office.Code, office.Label, meters / 1000m, "CALCULATED",
            SiteVisitPricing.CalculateRoadFee(meters, tariff), tariff.Version, office.MapsUrl,
            systemRoute?.DistanceMeters, systemRoute?.DurationSeconds, leadTime.Enabled ? leadTime.Version : null, snapshot, Tariff: tariff, CalculatedAt: clock.GetUtcNow());
        return preview with { QuoteId = quotes.Store(new(id, Actor, revision, processingVersion, office, destination, preview)) };
    }

    private static ValidationException InvalidReturnRoute()
    {
        const string message = "Không tìm được tuyến đường từ trang trại về trụ sở. Vui lòng kiểm tra lại vị trí hoặc trụ sở đã chọn.";
        return new ValidationException(message, [new FluentValidation.Results.ValidationFailure("returnRoute", message)]);
    }

    private SiteVisitRouteQuote RequireQuote(Guid quoteId, int id, int revision, int processingVersion,
        SiteVisitOffice? office, SiteVisitCoordinates? destination)
    {
        var quote = quotes.Find(quoteId);
        if (quote is null || quote.ConsultationId != id || quote.ActorId != Actor || quote.Revision != revision ||
            quote.ProcessingVersion != processingVersion || quote.Office != office ||
            quote.Destination != destination)
            throw new ConflictException("Kết quả tuyến đường đã thay đổi hoặc hết hạn. Hãy tính lại.");
        return quote;
    }

    private async Task<SiteVisitFeePreview> RouteQuoteAsync(SiteVisitOffice? office, SiteVisitMapReference map, CancellationToken ct)
    {
        if (office?.Coordinates is not { IsValid: true } origin)
            throw new ValidationException("Trụ sở chưa có tọa độ đã xác nhận.");
        if (map.Destination is not { IsValid: true } destination)
            throw new ValidationException("Không xác định được tọa độ điểm ghim từ liên kết Google Maps.");
        var route = await routing.FindAsync(origin, destination, ct);
        var tariff = await policies.CurrentAsync(ct);
        var version = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            office, map.Url, destination, route, leadTime.Version, TariffVersion = tariff.Version
        })));
        return new(office.Code, office.Label, route.DistanceMeters / 1000m, "CALCULATED",
            SiteVisitPricing.CalculateRoadFee(route.DistanceMeters, tariff), version, office.MapsUrl,
            route.DistanceMeters, route.DurationSeconds, leadTime.Version, Tariff: tariff, CalculatedAt: clock.GetUtcNow());
    }

    public async Task<SiteVisitState> ChannelAsync(int id, SiteVisitChannelRequest request, CancellationToken ct)
    {
        if (request.Channel is not ("ONLINE" or "ON_SITE"))
            throw new ValidationException("Hình thức tư vấn không hợp lệ.");
        var offices = await OfficesAsync(ct);
        var tariff = await policies.CurrentAsync(ct);
        string? withdrawalReason = null;
        return await repository.WithVisitAsync(id, Actor, VisitAccess.Engineer, true, (lead, revisions, admin) =>
        {
            var now = clock.GetUtcNow();
            if (withdrawalReason is not null && revisions.LastOrDefault() is { } proposal)
            {
                lead.History.Add(new() { Action = ConsultationAction.FOLLOW_UP, Status = lead.Status, UserId = Actor,
                    CreatedAt = now, ContactResult = "SITE_VISIT_WITHDRAWN",
                    Notes = $"Phiên bản {proposal.Revision} ({proposal.ReviewStatus}): {withdrawalReason}" });
                proposal.ReviewStatus = "WITHDRAWN";
            }
            lead.History.Add(new() { Action = ConsultationAction.PROCESSING_CHANNEL_SELECTED, Status = lead.Status,
                UserId = Actor, CreatedAt = now, Notes = request.Channel });
            lead.Channel = request.Channel;
            lead.UpdatedAt = now;
            return State(lead, revisions, admin, offices, tariff);
        }, ct, beforeChannelChange: async (lead, revisions) =>
        {
            RequireRevision(revisions, request.ExpectedRevision);
            RequireProcessingVersion(lead, request.ExpectedProcessingVersion);
            if (lead.ProcessingChannel == request.Channel)
                throw new ConflictException("Hình thức này đang được áp dụng.");
            if (ChannelChangeBlock(lead, revisions) is { } reason)
                throw new ConflictException(reason);
            if (request.Channel != "ONLINE" || revisions.LastOrDefault() is not { Channel: "ON_SITE" } proposal
                || proposal.ReviewStatus == "WITHDRAWN") return;
            withdrawalReason = proposal.ReviewStatus == "PENDING"
                ? Required(request.Reason, 1000, "lý do thu hồi đề xuất")
                : Optional(request.Reason, 1000) ?? "Khách chuyển sang tư vấn trực tuyến.";
            foreach (var attempt in revisions.SelectMany(p => p.PayOsTransactions).Where(t => t.Status == "PENDING"))
                await VerifyAndDisableCheckoutAsync(attempt, ct);
        });
    }

    private async Task VerifyAndDisableCheckoutAsync(PayOsTransaction attempt, CancellationToken ct)
    {
        if (!payOs.IsConfigured || string.IsNullOrWhiteSpace(attempt.PaymentLinkId))
            throw new ConflictException("Chưa xác minh được link thanh toán. Hãy đối soát trước khi đổi hình thức.");

        PayOsProviderStatus state;
        try
        {
            state = await payOs.GetPaymentStatusAsync(attempt.OrderCode, ct);
            if (MatchesUnpaidCheckout(attempt, state) && state.Status == "Pending")
            {
                await payOs.CancelSiteVisitPaymentLinkAsync(attempt.OrderCode, ct);
                state = await payOs.GetPaymentStatusAsync(attempt.OrderCode, ct);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new ConflictException("Chưa xác minh được việc vô hiệu hóa link PayOS. Hãy thử lại hoặc đối soát.");
        }
        if (!MatchesUnpaidCheckout(attempt, state) || state.Status is not ("Cancelled" or "Expired" or "Failed"))
            throw new ConflictException("PayOS chưa xác nhận link đã đóng và chưa nhận tiền. Hãy đối soát trước khi đổi hình thức.");
        attempt.Status = state.Status == "Expired" ? "EXPIRED" : "FAILED";
        attempt.VerifiedAt = clock.GetUtcNow();
    }

    private static bool MatchesUnpaidCheckout(PayOsTransaction attempt, PayOsProviderStatus state) =>
        state.AmountPaid == 0 && state.OrderCode == attempt.OrderCode && state.AmountVnd == attempt.AmountVnd &&
        state.PaymentLinkId == attempt.PaymentLinkId;

    public async Task<SiteVisitState> ProposeAsync(int id, SiteVisitProposeRequest request, CancellationToken ct)
    {
        var preparationHours = request.PreparationDuration is { } preparation
            ? ParseDurationMinutes(preparation) / 60m : request.PreparationHours;
        var surveyMinutes = request.SurveyDuration is { } survey
            ? ParseDurationMinutes(survey) : request.SurveyDurationMinutes;
        SiteVisitFeePreview? routeQuote = null;
        SiteVisitTariff tariff = SiteVisitPricing.Tariff;
        SiteVisitOffice? quotedOffice = null;
        SiteVisitMapReference? map = null;
        if (leadTime.Enabled && request.QuoteId is null)
        {
            var needsRoute = await repository.WithVisitAsync(id, Actor, VisitAccess.Engineer, false,
                (lead, revisions, _) =>
                {
                    RequireProcessingVersion(lead, request.ExpectedProcessingVersion);
                    RequireSiteVisitSelection(lead, request.Channel);
                    var latest = revisions.LastOrDefault();
                    if (request.ExpectedRevision != (latest?.Revision ?? 0))
                        throw new ConflictException("Hãy tải lại phiên bản báo cáo hiện hành.");
                    return latest?.ReviewStatus != "RESCHEDULE_REQUESTED" && !ReturnedTimeRevision(latest, revisions) && (request.Channel ?? lead.ProcessingChannel ?? latest?.Channel) == "ON_SITE";
                }, ct);
            if (needsRoute)
            {
                quotedOffice = (await OfficesAsync(ct)).SingleOrDefault(x => x.Code == request.OfficeCode);
                map = await maps.ResolveAsync(request.MapsUrl, ct);
                routeQuote = await RouteQuoteAsync(quotedOffice, map, ct);
            }
        }
        return await Change(id, request.ExpectedRevision, VisitAccess.Engineer, (lead, revisions, now, offices) =>
        {
            RequireProcessingVersion(lead, request.ExpectedProcessingVersion);
            RequireSiteVisitSelection(lead, request.Channel);
            if (revisions.SelectMany(x => x.PayOsTransactions).Any(PayOsService.IsUnresolved))
                throw new ConflictException("Chưa rõ kết quả thanh toán. Vui lòng đối soát trước khi gửi đề xuất khác.");
            var previous = revisions.LastOrDefault();
            if (previous is not null && (previous.ReviewStatus == "RESCHEDULE_REQUESTED" || ReturnedTimeRevision(previous, revisions)))
            {
                if (routeQuote is not null || request.QuoteId is not null || request.Destination is not null)
                    throw new ConflictException("Yêu cầu hẹn lại đã thay đổi. Hãy tải lại hồ sơ.");
                if (request.ProposedAt is not DateTimeOffset proposedAt || proposedAt <= now)
                    throw new ValidationException("Hãy chọn giờ hẹn mới trong tương lai.");
                var rescheduled = TimeRevision(id, previous, Actor, proposedAt, now);
                if (leadTime.Enabled)
                    leadTime.ApplySchedule(rescheduled, preparationHours, now);
                rescheduled.InheritedPaymentProposalId = ReceiptFor(previous, revisions)?.ProposalId;
                SiteVisitLeadTimePolicy.ApplyReturnPlan(rescheduled, surveyMinutes, previous.ReturnDurationSeconds);
                revisions.Add(rescheduled);
                return;
            }
            if (revisions.Any(x => x.Payment is not null) || previous is { ScheduledAt: not null, ReviewStatus: not "WITHDRAWN" })
                throw new ConflictException("Biên nhận và lịch đã xác nhận cần được quản trị viên đối soát.");
            if (lead.ProcessingVersion > 0 && (previous?.ReviewStatus == "PENDING" || previous is { Channel: "ON_SITE", ReviewStatus: "APPROVED" }))
                throw new ConflictException("Báo cáo chi phí hiện tại đã được gửi.");
            var reason = Optional(request.Reason, 1000);
            var proposal = new SiteVisitProposal { ConsultationId = id, Revision = (previous?.Revision ?? 0) + 1,
                Channel = "ON_SITE", ChangeReason = reason, CreatedBy = Actor, CreatedAt = now };
            var selectedOffice = offices.SingleOrDefault(x => x.Code == request.OfficeCode);
            if (request.Destination is not null && request.QuoteId is null)
                throw new ConflictException("Hãy lấy kết quả tuyến đường mới trước khi gửi.");
            if (leadTime.Enabled && request.QuoteId is null && (routeQuote is null || quotedOffice != selectedOffice))
                throw new ConflictException("Tuyến hoặc trụ sở đã thay đổi. Hãy tính lại phí.");
            var fee = request.QuoteId is Guid quoteId
                ? RequireQuote(quoteId, id, request.ExpectedRevision!.Value, lead.ProcessingVersion, selectedOffice, request.Destination).Preview
                : routeQuote ?? pricing.Preview(request.OfficeCode, request.DistanceKm ?? 0, offices, tariff);
            if (fee.Status == "ROUTE_UNAVAILABLE")
                throw new ConflictException("Hãy thử lại hoặc xác nhận kết quả tham khảo trước khi gửi.");
            if (fee.Status == "PRICING_NOT_CONFIGURED") throw new BusinessRuleException("PRICING_NOT_CONFIGURED");
            if (fee.Tariff != tariff)
                throw new ConflictException("Biểu phí đã thay đổi. Hãy xem lại báo giá mới trước khi gửi.");
            if (fee.PricingVersion != request.PricingVersion || string.IsNullOrWhiteSpace(request.PricingVersion))
                throw new ConflictException("Giá đã thay đổi. Vui lòng xem lại phí mới nhất.");
            if (request.ProposedAt is null || request.ProposedAt <= now) throw new ValidationException("Thời điểm đề xuất phải ở tương lai.");
            proposal.OfficeCode = fee.OfficeCode;
            proposal.OfficeLabel = fee.OfficeLabel;
            proposal.OfficeMapsUrl = fee.OfficeMapsUrl;
            proposal.DistanceKm = decimal.Round(fee.DistanceKm, 2);
            proposal.GardenAddress = lead.PreferredChannel == null
                ? Optional(request.GardenAddress, 500) : Required(request.GardenAddress, 500, "gardenAddress");
            proposal.VisitNotes = Optional(request.VisitNotes, 1000);
            proposal.MapsUrl = fee.Route is { } snapshot
                ? FormattableString.Invariant($"https://www.google.com/maps?q={snapshot.Destination.Latitude},{snapshot.Destination.Longitude}")
                : map?.Url ?? SiteVisitPricing.ValidateMapsUrl(request.MapsUrl);
            proposal.ProposedAt = request.ProposedAt.Value.ToUniversalTime();
            proposal.PricingVersion = fee.PricingVersion;
            if (request.ManualAmountVnd != null || request.ManualReason != null)
                throw new ValidationException("Phí tư vấn tại vườn được hệ thống tính theo biểu phí.");
            proposal.AmountVnd = fee.AmountVnd ?? throw new BusinessRuleException("PRICING_NOT_CONFIGURED");
            proposal.PricingMethod = "CALCULATED";
            proposal.TariffVersion = tariff.Version;
            proposal.PricingSnapshotJson = JsonSerializer.Serialize(new SiteVisitPricingSnapshot(tariff,
                fee.Route?.AppliedDistanceMeters ?? fee.RouteDistanceMeters ?? fee.DistanceKm * 1000m,
                fee.Route?.Adjustment?.Source ?? (fee.RouteDistanceMeters.HasValue ? "OSRM" : "DECLARED"),
                fee.CalculatedAt ?? now), RouteJson);
            proposal.RouteDistanceMeters = fee.RouteDistanceMeters;
            proposal.DrivingDurationSeconds = fee.DrivingDurationSeconds;
            if (fee.Route is not null) proposal.RouteSnapshotJson = JsonSerializer.Serialize(fee.Route, RouteJson);
            if (leadTime.Enabled)
                leadTime.ApplySchedule(proposal, preparationHours, now);
            SiteVisitLeadTimePolicy.ApplyReturnPlan(proposal, surveyMinutes, fee.Route?.ReturnDurationSeconds);
            revisions.Add(proposal);
        }, ct, async () => tariff = await policies.CurrentAsync(ct, lockForProposal: true));
    }

    private static int ParseDurationMinutes(string duration)
    {
        var separator = duration.IndexOf('.');
        var hoursLength = separator < 0 ? duration.Length - 2 : separator;
        if (hoursLength < 2 || duration.Length != hoursLength + (separator < 0 ? 2 : 3) ||
            !int.TryParse(duration.AsSpan(0, hoursLength), NumberStyles.None, CultureInfo.InvariantCulture, out var hours) ||
            !int.TryParse(duration.AsSpan(duration.Length - 2), NumberStyles.None, CultureInfo.InvariantCulture, out var minutes) ||
            minutes > 59 || hours > (int.MaxValue - minutes) / 60)
            throw new ValidationException("Nhập thời lượng theo định dạng HH.mm hoặc HHmm, với số phút từ 00 đến 59.");
        return hours * 60 + minutes;
    }

    public Task<SiteVisitState> ReviewAsync(int id, SiteVisitReviewRequest request, string ip, CancellationToken ct) =>
        Change(id, request.ExpectedRevision, VisitAccess.Administrator, (lead, revisions, now, offices) =>
        {
            var p = Latest(revisions);
            if (request.Decision == "REQUEST_RESCHEDULE")
            {
                var receipt = ReceiptFor(p, revisions);
                var cannotKeepSchedule = receipt is null ? DeadlinePassed(p, now) || p.ProposedAt <= now
                    : (p.WorkStartAt ?? p.ProposedAt) <= now ||
                      (SiteVisitLeadTimePolicy.PaymentCutoff(p) is { } cutoff && receipt.PaidAt >= cutoff);
                var affected = p.AffectedAt.HasValue && p.DepartedAt is null;
                var interrupted = p.ReturnedAt.HasValue && p.WorkIssue is not null && p.SurveyCompletedAt is null;
                if ((p.ReviewStatus != "APPROVED" && !(affected && p.ReviewStatus == "PENDING")) ||
                    lead.ProcessingChannel != "ON_SITE" || p.Channel != "ON_SITE"
                    || p.ProposedAt is null || lead.EngineerId is null ||
                    !(affected || interrupted || p.AmountVnd > 0 && p.ScheduledAt is null && cannotKeepSchedule))
                    throw new ConflictException("Chỉ có thể yêu cầu hẹn lại cho hồ sơ tại vườn đã duyệt, chưa chốt và không còn đủ điều kiện giữ lịch.");
                if (revisions.SelectMany(x => x.PayOsTransactions).Any(PayOsService.IsUnresolved))
                    throw new ConflictException("Hãy đối soát đơn PayOS hiện tại trước khi yêu cầu hẹn lại.");
                p.ReviewStatus = "RESCHEDULE_REQUESTED";
                return;
            }
            if (p.ReviewStatus != "PENDING") throw new ConflictException("Chỉ có thể duyệt phiên bản đang chờ.");
            if (request.Decision is not ("APPROVE" or "RETURN")) throw new ValidationException("Chọn duyệt (APPROVE) hoặc trả lại (RETURN).");
            p.ReviewReason = request.Decision == "RETURN" ? Required(request.Reason, 1000, "reason") : Optional(request.Reason, 1000);
            p.ReviewStatus = request.Decision == "APPROVE" ? "APPROVED" : "RETURNED";
            p.ReviewedAt = now;
            p.ReviewedBy = Actor;
            if (p.ReviewStatus == "APPROVED")
            {
                lead.Channel = p.Channel;
                if (p.Channel == "ON_SITE")
                {
                    if ((p.WorkStartAt ?? p.ProposedAt) <= now)
                        throw new ConflictException("Thời điểm bắt đầu công tác đã qua. Hãy trả báo cáo để kỹ sư cập nhật.");
                    if (p.AmountVnd > 0 && DeadlinePassed(p, now))
                        throw new ConflictException("Đã qua hạn chuẩn bị hoặc thanh toán. Hãy trả báo cáo để kỹ sư hẹn lại.");
                    if (p.InheritedPaymentProposalId.HasValue && p.AmountVnd > 0 && !TrySchedulePaid(lead, revisions, now))
                        throw new ConflictException("Không thể chốt lịch bằng biên nhận đã kế thừa. Hãy kiểm tra lại.");
                    if (p.AmountVnd == 0)
                    {
                        p.ScheduledBy = Actor;
                        p.ScheduledAt = now;
                        p.WorkStatus = "WAITING_DEPARTURE";
                    }
                }
            }
        }, ct);

    public Task<SiteVisitState> ConfirmAsync(int id, SiteVisitConfirmRequest request, CancellationToken ct) =>
        Change(id, request.ExpectedRevision, VisitAccess.Administrator, (lead, revisions, now, offices) =>
        {
            var p = Latest(revisions);
            if (lead.PreferredChannel != null) throw new ConflictException("Yêu cầu này cần thanh toán qua cổng thanh toán trực tuyến.");
            if (revisions.SelectMany(x => x.PayOsTransactions).Any(PayOsService.IsUnresolved))
                throw new ConflictException("Hãy đối soát đơn PayOS trước khi ghi nhận thanh toán.");
            if (p.ReviewStatus != "APPROVED" || p.AmountVnd == 0 || ReceiptFor(p, revisions) != null || p.ScheduledAt != null)
                throw new ConflictException("Phiên bản này không thể nhận thanh toán.");
            if (request.PaidAmountVnd != p.AmountVnd) throw new BusinessRuleException("Số tiền thanh toán không khớp với phí đã duyệt.");
            if (request.PaidAt == default || request.PaidAt > now) throw new ValidationException("Thời điểm thanh toán không được ở tương lai.");
            var reference = Required(request.Reference, 200, "reference");
            var bills = EvidenceImages.Encode(EvidenceImages.Decode(request.Bills));
            if (bills.Length == 0) throw new ValidationException("Đính kèm chứng từ thanh toán bên ngoài.");
            p.Payment = new() { PaidAmountVnd = request.PaidAmountVnd, PaidAt = request.PaidAt.ToUniversalTime(), Reference = reference,
                Bill = new() { ImagesJson = JsonSerializer.Serialize(bills) }, VerifiedAt = now, VerifiedBy = Actor };
        }, ct);

    public Task<SiteVisitState> ScheduleAsync(int id, SiteVisitScheduleRequest request, CancellationToken ct) =>
        Change(id, request.ExpectedRevision, VisitAccess.Administrator, (lead, revisions, now, offices) =>
        {
            Schedule(revisions, now, Actor);
        }, ct);

    public static bool TrySchedulePaid(Consultation lead, List<SiteVisitProposal> revisions, DateTimeOffset now)
    {
        var p = revisions.LastOrDefault();
        if (p is null || lead.Status != ConsultationStatus.IN_PROGRESS || lead.EngineerId is null ||
            lead.ProcessingChannel != "ON_SITE" || p.ProposedAt is null || p.AffectedAt != null ||
            p.DepartedAt != null || p.WorkStatus != null || p.AmountVnd <= 0 ||
            ReceiptFor(p, revisions) is not { } receipt || receipt.PaidAmountVnd != p.AmountVnd)
            return false;
        try { Schedule(revisions, now, null); }
        catch (ConflictException) { return false; }
        return true;
    }

    private static void Schedule(List<SiteVisitProposal> revisions, DateTimeOffset now, int? actor)
    {
        if (revisions.SelectMany(x => x.PayOsTransactions).Any(PayOsService.IsUnresolved))
            throw new ConflictException("Chưa rõ kết quả thanh toán PayOS. Vui lòng đối soát trước khi lên lịch.");
        var p = Latest(revisions);
        var receipt = ReceiptFor(p, revisions);
        if (p.Channel != "ON_SITE" || p.ReviewStatus != "APPROVED" || p.ScheduledAt != null || (p.AmountVnd > 0 && receipt == null))
            throw new ConflictException("Lượt khảo sát phải được duyệt, đã thanh toán hoặc miễn phí, và chưa lên lịch.");
        if ((p.WorkStartAt ?? p.ProposedAt) <= now)
            throw new ConflictException("Thời điểm bắt đầu công tác đã qua. Cần hẹn lại.");
        if (p.AmountVnd > 0 && SiteVisitLeadTimePolicy.PaymentCutoff(p) is { } cutoff
            && (receipt?.PaidAt ?? now) >= cutoff)
            throw new ConflictException("Khoản thanh toán nằm ngoài hạn chuẩn bị. Cần xử lý lịch hẹn thủ công.");
        p.ScheduledBy = actor;
        p.ScheduledAt = now;
        p.WorkStatus = "WAITING_DEPARTURE";
    }

    public Task<SiteVisitState> DepartAsync(int id, SiteVisitDepartRequest request, CancellationToken ct) =>
        Change(id, request.ExpectedRevision, VisitAccess.Engineer, (lead, revisions, now, _) =>
        {
            var proposal = Latest(revisions);
            RequireWorkEligibility(lead, proposal, revisions);
            var status = EffectiveWorkStatus(lead, proposal, revisions);
            if (status == "TRAVELING") return;
            if (status != "WAITING_DEPARTURE")
                throw new ConflictException("Công tác không ở trạng thái chờ xuất phát.");
            if (CanDepartReason(lead, proposal, revisions, false, status, now) is { } reason)
                throw new ConflictException(reason);
            proposal.WorkStatus = "TRAVELING";
            proposal.DepartedAt = now;
            proposal.WorkEngineerId = Actor;
            lead.History.Add(new() { Action = ConsultationAction.SITE_VISIT_DEPARTED, Status = lead.Status,
                UserId = Actor, CreatedAt = now, Notes = proposal.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture) });
        }, ct);

    public Task<SiteVisitState> ArriveAsync(int id, SiteVisitArriveRequest request, CancellationToken ct) =>
        Change(id, request.ExpectedRevision, VisitAccess.Engineer, (lead, revisions, now, _) =>
        {
            var proposal = Latest(revisions);
            RequireWorkEligibility(lead, proposal, revisions);
            var status = EffectiveWorkStatus(lead, proposal, revisions);
            if (request.UpdateEvidence)
            {
                if (status != "ARRIVED" || proposal.ArrivedAt is null)
                    throw new ConflictException("Chỉ có thể cập nhật ảnh xác nhận trước khi bắt đầu khảo sát.");
                proposal.ArrivalEvidenceJson = EncodeArrivalEvidence(request.Images);
                return;
            }
            if ((status is "ARRIVED" or "SURVEYING" or "COMPLETED") && proposal.ArrivedAt is not null) return;
            if (status != "TRAVELING") throw new ConflictException("Chỉ có thể xác nhận đến nơi khi đang di chuyển.");
            if (proposal.DepartedAt is not { } departedAt || now < departedAt)
                throw new ConflictException("Thiếu thời điểm xuất phát hợp lệ để xác nhận đến trang trại.");
            proposal.ArrivalEvidenceJson = EncodeArrivalEvidence(request.Images);
            proposal.ArrivedAt = now;
            // ARRIVED is derived from ArrivedAt + a missing SurveyStartedAt; keep the existing
            // persisted status vocabulary so this transition does not require a schema migration.
            proposal.WorkStatus = null;
            lead.History.Add(new() { Action = ConsultationAction.SITE_VISIT_ARRIVED, Status = lead.Status,
                UserId = Actor, CreatedAt = now, Notes = proposal.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture) });
        }, ct);

    private static string EncodeArrivalEvidence(EvidenceImageData[]? input)
    {
        var images = EvidenceImages.Encode(EvidenceImages.Decode(input));
        if (images.Length == 0) throw new ValidationException("Đính kèm ít nhất một ảnh tổng quan trang trại hợp lệ.");
        return JsonSerializer.Serialize(images, RouteJson);
    }

    public Task<SiteVisitState> StartSurveyAsync(int id, SiteVisitStartSurveyRequest request, CancellationToken ct) =>
        Change(id, request.ExpectedRevision, VisitAccess.Engineer, (lead, revisions, now, _) =>
        {
            var proposal = Latest(revisions);
            RequireWorkEligibility(lead, proposal, revisions);
            var status = EffectiveWorkStatus(lead, proposal, revisions);
            if (status is "SURVEYING" or "COMPLETED") return;
            if (status != "ARRIVED" || proposal.ArrivedAt is not { } arrivedAt)
                throw new ConflictException("Cần xác nhận đã đến trang trại trước khi bắt đầu khảo sát.");
            if (proposal.SurveyStartedAt is not null)
                throw new ConflictException("Thời điểm bắt đầu khảo sát đã được ghi nhận.");
            if (now < arrivedAt)
                throw new ConflictException("Thời gian máy chủ chưa đến mốc xác nhận đến trang trại.");
            proposal.SurveyStartedAt = now;
            proposal.WorkStatus = "SURVEYING";
            lead.History.Add(new() { Action = ConsultationAction.SITE_VISIT_SURVEY_STARTED, Status = lead.Status,
                UserId = Actor, CreatedAt = now, Notes = proposal.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture) });
        }, ct);

    public static bool CanRecordOnSiteSurvey(Consultation lead, SiteVisitProposal? proposal, List<SiteVisitProposal> revisions) =>
        lead.Status == ConsultationStatus.IN_PROGRESS && lead.ProcessingChannel == "ON_SITE" &&
        proposal is { Channel: "ON_SITE", ReviewStatus: "APPROVED", ScheduledAt: not null, ArrivedAt: not null,
            SurveyStartedAt: not null, ArrivalEvidenceJson: not (null or "" or "[]") } &&
        (proposal.AmountVnd == 0 || ReceiptFor(proposal, revisions) is not null) &&
        !revisions.SelectMany(p => p.PayOsTransactions).Any(PayOsService.IsUnresolved);

    private static void RequireWorkEligibility(Consultation lead, SiteVisitProposal proposal, List<SiteVisitProposal> revisions)
    {
        if (lead.Status != ConsultationStatus.IN_PROGRESS || lead.ProcessingChannel != "ON_SITE" || proposal.Channel != "ON_SITE" ||
            proposal.ReviewStatus != "APPROVED" || proposal.ScheduledAt is null || proposal.ProposedAt is null ||
            (proposal.AmountVnd > 0 && ReceiptFor(proposal, revisions) is null) ||
            proposal.PayOsTransactions.Any(PayOsService.IsUnresolved))
            throw new ConflictException("Cần có yêu cầu ON_SITE hợp lệ, đã thanh toán nếu có phí và đã được Admin chốt lịch.");
    }

    private static string? EffectiveWorkStatus(Consultation lead, SiteVisitProposal proposal, List<SiteVisitProposal> revisions)
    {
        if (proposal.WorkStatus is not null) return proposal.WorkStatus;
        var revision = proposal.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (proposal.SurveyCompletedAt is not null || lead.SiteVisitCompletedAt(proposal.Revision) is not null ||
            lead.History.Any(x => x.Action == ConsultationAction.SITE_VISIT_COMPLETED && x.Notes == revision)) return "COMPLETED";
        if (proposal.SurveyStartedAt is not null || lead.History.Any(x => x.Action == ConsultationAction.SITE_VISIT_SURVEY_STARTED && x.Notes == revision)) return "SURVEYING";
        if (proposal.ArrivedAt is not null || lead.History.Any(x => x.Action == ConsultationAction.SITE_VISIT_ARRIVED && x.Notes == revision)) return "ARRIVED";
        if (proposal.DepartedAt is not null || lead.History.Any(x => x.Action == ConsultationAction.SITE_VISIT_DEPARTED && x.Notes == revision)) return "TRAVELING";
        return proposal.Revision == revisions.LastOrDefault()?.Revision && HasUnstartedEligibleWork(lead, proposal, revisions)
            ? "WAITING_DEPARTURE" : null;
    }

    private static bool HasUnstartedEligibleWork(Consultation lead, SiteVisitProposal proposal, List<SiteVisitProposal> revisions) =>
        lead.Status == ConsultationStatus.IN_PROGRESS && lead.ProcessingChannel == "ON_SITE" && proposal.Channel == "ON_SITE" &&
        proposal.ReviewStatus == "APPROVED" && proposal.ScheduledAt is not null && proposal.ProposedAt is not null &&
        (proposal.AmountVnd == 0 || ReceiptFor(proposal, revisions) is not null) &&
        !revisions.SelectMany(x => x.PayOsTransactions).Any(PayOsService.IsUnresolved) &&
        proposal.WorkStatus is null or "WAITING_DEPARTURE" &&
        proposal.DepartedAt is null && proposal.ArrivedAt is null && proposal.SurveyStartedAt is null && proposal.SurveyCompletedAt is null &&
        !lead.History.Any(x => x.Notes == proposal.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture) &&
            (x.Action is ConsultationAction.SITE_VISIT_DEPARTED or ConsultationAction.SITE_VISIT_ARRIVED or ConsultationAction.SITE_VISIT_SURVEY_STARTED)) &&
        lead.SiteVisitCompletedAt(proposal.Revision) is null && !lead.History.Any(x =>
            x.Action is ConsultationAction.SURVEY_RECORDED or ConsultationAction.SURVEY_REPORT_SUBMITTED or
                ConsultationAction.SURVEY_REPORT_APPROVED or ConsultationAction.SITE_VISIT_COMPLETED);

    private static void RequireProcessingVersion(Consultation lead, int? expected)
    {
        if ((expected ?? 0) != lead.ProcessingVersion)
            throw new ConflictException("Hồ sơ đã được cập nhật ở một phiên làm việc khác. Vui lòng tải lại dữ liệu.");
    }

    private static void RequireSiteVisitSelection(Consultation lead, string? requested)
    {
        if (lead.ProcessingChannel != "ON_SITE" || requested is not (null or "ON_SITE"))
            throw new ConflictException("Hãy chọn tư vấn tại vườn trước khi gửi báo cáo chi phí và lịch khảo sát.");
    }

    private static string? ChannelChangeBlock(Consultation lead, List<SiteVisitProposal> revisions)
    {
        if (revisions.Any(p => p.DepartedAt != null) || lead.History.Any(h => h.Action == ConsultationAction.SITE_VISIT_DEPARTED))
            return "Không thể đổi hình thức sau khi kỹ sư đã xuất phát.";
        if (revisions.Any(p => p.Payment != null || p.PayOsTransactions.Any(t => t.PaidAt != null || t.Status == "SUCCEEDED")))
            return "Không thể đổi hình thức sau khi đã thanh toán phí khảo sát.";
        if (revisions.SelectMany(p => p.PayOsTransactions).Any(t => t.Status is not ("PENDING" or "FAILED" or "EXPIRED" or "CANCELLED")))
            return "Cần đối soát giao dịch PayOS trước khi đổi hình thức.";
        if (revisions.LastOrDefault() is { Channel: "ONLINE", ReviewStatus: "PENDING" })
            return "Cần xử lý đề xuất chuyển hình thức cũ đang chờ duyệt trước.";
        if (lead.Status != ConsultationStatus.IN_PROGRESS ||
            lead.History.LastOrDefault(x => x.Action is ConsultationAction.INSTALLATION_SUBMITTED or ConsultationAction.INSTALLATION_APPROVED or ConsultationAction.INSTALLATION_RETURNED)?.Action
                is ConsultationAction.INSTALLATION_SUBMITTED or ConsultationAction.INSTALLATION_APPROVED)
            return "Trạng thái hiện tại của hồ sơ không cho phép thay đổi hình thức.";
        return null;
    }

    private static bool ReturnedTimeRevision(SiteVisitProposal? proposal, List<SiteVisitProposal> revisions) =>
        proposal is { ReviewStatus: "RETURNED", DepartedAt: null, InheritedPaymentProposalId: not null }
        && ReceiptFor(proposal, revisions) != null;

    public static SiteVisitProposal TimeRevision(int id, SiteVisitProposal previous, int actor,
        DateTimeOffset proposedAt, DateTimeOffset now) => new()
        {
            ConsultationId = id, Revision = previous.Revision + 1, Channel = previous.Channel,
            OfficeCode = previous.OfficeCode, OfficeLabel = previous.OfficeLabel, OfficeMapsUrl = previous.OfficeMapsUrl,
            DistanceKm = previous.DistanceKm, GardenAddress = previous.GardenAddress, MapsUrl = previous.MapsUrl,
            VisitNotes = previous.VisitNotes,
            RouteDistanceMeters = previous.RouteDistanceMeters, DrivingDurationSeconds = previous.DrivingDurationSeconds,
            ProposedAt = proposedAt.ToUniversalTime(), AmountVnd = previous.AmountVnd,
            PricingMethod = previous.PricingMethod, PricingVersion = previous.PricingVersion,
            ManualReason = previous.ManualReason, ChangeReason = previous.ChangeReason,
            RouteSnapshotJson = previous.RouteSnapshotJson, PricingSnapshotJson = previous.PricingSnapshotJson, TariffVersion = previous.TariffVersion,
            CreatedBy = actor, CreatedAt = now
        };

    public static SiteVisitPayment? ReceiptFor(SiteVisitProposal proposal, List<SiteVisitProposal> revisions)
    {
        if (proposal.Payment is { } own) return own;
        if (proposal.InheritedPaymentProposalId is not int source) return null;
        var original = revisions.SingleOrDefault(x => x.Id == source);
        return original is { Payment: { } receipt } && original.Revision < proposal.Revision &&
            receipt.ProposalId == original.Id && receipt.PaidAmountVnd == proposal.AmountVnd &&
            original.ConsultationId == proposal.ConsultationId && original.Channel == proposal.Channel &&
            original.AmountVnd == proposal.AmountVnd && original.OfficeCode == proposal.OfficeCode &&
            original.GardenAddress == proposal.GardenAddress && original.MapsUrl == proposal.MapsUrl &&
            original.RouteSnapshotJson == proposal.RouteSnapshotJson && original.PricingSnapshotJson == proposal.PricingSnapshotJson &&
            original.RouteDistanceMeters == proposal.RouteDistanceMeters && original.DrivingDurationSeconds == proposal.DrivingDurationSeconds
            ? receipt : null;
    }

    private static bool CanComplete(Consultation lead, SiteVisitProposal? proposal, List<SiteVisitProposal> revisions, DateTimeOffset now) =>
        proposal?.WorkStatus == "SURVEYING" && lead.Status == ConsultationStatus.IN_PROGRESS && lead.ProcessingChannel == "ON_SITE";

    private static string? CanDepartReason(Consultation lead, SiteVisitProposal proposal, List<SiteVisitProposal> revisions,
        bool admin, string? status, DateTimeOffset now)
    {
        if (admin) return "Chỉ kỹ sư được phân công mới có thể bắt đầu di chuyển.";
        if (proposal.DepartedAt == null && proposal.ProposedAt is { } appointment && Mf01Departure.IsExpired(now, appointment))
            return Mf01Departure.Expired;
        if (proposal.AffectedAt.HasValue) return "Lịch công tác bị ảnh hưởng. Hãy liên hệ khách để hẹn lại hoặc phối hợp với Admin.";
        if (proposal.Revision != revisions.LastOrDefault()?.Revision) return "Lịch khảo sát này không còn là phiên bản hiện hành.";
        if (status != "WAITING_DEPARTURE") return "Công tác không ở trạng thái chờ xuất phát.";
        if (!HasUnstartedEligibleWork(lead, proposal, revisions))
            return "Cần có lịch ON_SITE đã duyệt, đã chốt và đã thanh toán nếu có phí.";
        if (!SiteVisitLeadTimePolicy.TryResolveWorkStartAt(proposal, out _))
            return "Không đủ dữ liệu thời gian chuẩn bị và OSRM để xác định mốc công tác.";
        return null;
    }

    public Task<IReadOnlyList<SiteVisitCalendarItem>> CalendarAsync(int year, int month, CancellationToken ct)
    {
        if (year is < 2000 or > 9998 || month is < 1 or > 12)
            throw new ValidationException("Tháng lịch công tác không hợp lệ.");
        var from = new DateTimeOffset(year, month, 1, 0, 0, 0, TimeSpan.FromHours(7));
        return repository.CalendarAsync(Actor, from.ToUniversalTime(), from.AddMonths(1).ToUniversalTime(), ct);
    }

    public Task<SiteVisitState> CompleteAsync(int id, SiteVisitCompleteRequest request, CancellationToken ct) =>
        Change(id, request.ExpectedRevision, VisitAccess.Engineer, (lead, revisions, now, _) =>
        {
            var proposal = Latest(revisions);
            RequireWorkEligibility(lead, proposal, revisions);
            if (proposal.WorkStatus == "WAITING_RETURN") return;
            if (proposal.SurveyDurationMinutes is null)
                throw new ConflictException("Lịch cũ hoàn thành công tác khi gửi báo cáo khảo sát.");
            var issue = Optional(request.Issue, 1000);
            var status = EffectiveWorkStatus(lead, proposal, revisions);
            if (issue is null)
                throw new ConflictException("Gửi báo cáo khảo sát và đề xuất thiết bị để hoàn thành khảo sát.");
            if (status is not ("SURVEYING" or "TRAVELING" or "ARRIVED"))
                throw new ConflictException("Công tác chưa ở bước có thể báo gián đoạn.");
            proposal.WorkIssue = issue;
            proposal.WorkStatus = "WAITING_RETURN";
        }, ct);

    public Task<SiteVisitState> ReturnAsync(int id, SiteVisitCompleteRequest request, bool arrived, CancellationToken ct) =>
        Change(id, request.ExpectedRevision, VisitAccess.Engineer, (lead, revisions, now, _) =>
        {
            var proposal = Latest(revisions);
            RequireWorkEligibility(lead, proposal, revisions);
            if (arrived ? proposal.ReturnedAt.HasValue : proposal.ReturnStartedAt.HasValue) return;
            if (proposal.WorkStatus != (arrived ? "RETURNING" : "WAITING_RETURN"))
                throw new ConflictException("Công tác chưa ở bước quay về tương ứng.");
            if (arrived)
            {
                if (!proposal.ReturnStartedAt.HasValue || proposal.ReturnStartedAt > now)
                    throw new ConflictException("Hãy bắt đầu quay về trước khi xác nhận đã về trụ sở.");
                proposal.ReturnedAt = now;
                proposal.WorkStatus = "COMPLETED";
                lead.History.Add(new() { Action = ConsultationAction.SITE_VISIT_COMPLETED, Status = lead.Status,
                    UserId = Actor, CreatedAt = now, Notes = proposal.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture) });
            }
            else
            {
                proposal.ReturnStartedAt = now;
                proposal.WorkStatus = "RETURNING";
            }
        }, ct);

    private async Task<SiteVisitState> Change(int id, int? expected, VisitAccess access, Action<Consultation,List<SiteVisitProposal>,DateTimeOffset,IReadOnlyList<SiteVisitOffice>> apply, CancellationToken ct, Func<Task>? beforeMutation = null)
    {
        var offices = await OfficesAsync(ct);
        var tariff = await policies.CurrentAsync(ct);
        return await repository.WithVisitAsync(id, Actor, access, true, (lead, revisions, admin) =>
        {
            RequireRevision(revisions, expected);
            var now = clock.GetUtcNow();
            apply(lead, revisions, now, offices);
            lead.UpdatedAt = now;
            return State(lead, revisions, admin, offices, tariff);
        }, ct, beforeMutation);

    }

    private SiteVisitState State(Consultation lead, List<SiteVisitProposal> revisions, bool admin, IReadOnlyList<SiteVisitOffice> offices, SiteVisitTariff tariff)
    {
        var serverNow = clock.GetUtcNow();
        var history = revisions.Select(p =>
        {
            var payment = ReceiptFor(p, revisions) is not {} r ? null : new SiteVisitPaymentView(r.PaidAmountVnd, r.PaidAt, r.Reference, r.VerifiedBy,
                r.VerifiedAt, admin && r.Bill != null ? JsonSerializer.Deserialize<EvidenceImageData[]>(r.Bill.ImagesJson) : null, r.Source);
            var workStatus = EffectiveWorkStatus(lead, p, revisions);
            var resolvedWorkStartAt = SiteVisitLeadTimePolicy.TryResolveWorkStartAt(p, out var startAt) ? startAt : (DateTimeOffset?)null;
            var departureReason = CanDepartReason(lead, p, revisions, admin, workStatus, serverNow);
            var expectedDepartureAt = SiteVisitLeadTimePolicy.TryCalculateExpectedDepartureAt(p, out var expectedDeparture)
                ? expectedDeparture : (DateTimeOffset?)null;
            return new SiteVisitSnapshot(p.Revision, p.Channel, p.OfficeCode, p.OfficeLabel, p.DistanceKm, p.MapsUrl, p.ProposedAt,
                p.AmountVnd, p.PricingMethod, p.PricingVersion, p.ManualReason, p.ChangeReason, p.CreatedBy, p.CreatedAt, p.ReviewStatus,
                p.ReviewReason, p.ReviewedBy, p.ReviewedAt, p.AmountVnd == 0 ? "NOT_REQUIRED" : payment == null ? "UNPAID" : "CONFIRMED",
                payment, p.ScheduledBy, p.ScheduledAt, p.PayOsTransactions.OrderByDescending(t => t.CreatedAt).ThenByDescending(t => t.Id).FirstOrDefault() is {} attempt
                    ? new PayOsAttemptView(attempt.OrderCode, attempt.PaymentLinkId, PayOsService.DisplayStatus(attempt, clock.GetUtcNow()), attempt.ExpiresAt,
                        attempt.Status == "PENDING" && attempt.ExpiresAt > clock.GetUtcNow() ? attempt.CheckoutUrl : null,
                        attempt.Status == "PENDING" && attempt.ExpiresAt > clock.GetUtcNow() ? attempt.QrCode : null,
                        attempt.CreatedAt, attempt.AmountVnd) : null, p.GardenAddress, p.OfficeMapsUrl,
                p.RouteDistanceMeters, p.DrivingDurationSeconds, p.SuggestedLeadDays, p.ConfirmedLeadDays, p.LeadTimeReason,
                p.LeadTimePolicyVersion, p.PaymentDeadlineDate, p.RouteSnapshotJson is null ? null :
                    JsonSerializer.Deserialize<SiteVisitRouteSnapshot>(p.RouteSnapshotJson, RouteJson), p.TariffVersion,
                resolvedWorkStartAt, p.PaymentDeadlineAt, p.PaymentScheduleType, p.PaymentBufferMinutes, p.PaymentLinkValidityMinutes,
                p.PreparationDurationSeconds, p.PreparationReason, p.VisitNotes, p.WorkStatus, p.DepartedAt, p.ArrivedAt,
                p.SurveyStartedAt, p.SurveyCompletedAt, p.ArrivalEvidenceJson is null ? null :
                    JsonSerializer.Deserialize<EvidenceImageData[]>(p.ArrivalEvidenceJson, RouteJson))
            { PricingSnapshot = p.PricingSnapshotJson is null ? null : JsonSerializer.Deserialize<SiteVisitPricingSnapshot>(p.PricingSnapshotJson, RouteJson),
                WorkStatus = workStatus, CanDepart = departureReason is null, CanDepartReason = departureReason,
                ExpectedDepartureAt = expectedDepartureAt, SurveyDurationMinutes = p.SurveyDurationMinutes,
                ReturnDurationSeconds = p.ReturnDurationSeconds,
                ExpectedSurveyEndAt = p.SurveyDurationMinutes is int minutes ? p.ProposedAt?.AddMinutes(minutes) : null,
                ExpectedReturnAt = p.ExpectedReturnAt, ReturnStartedAt = p.ReturnStartedAt, ReturnedAt = p.ReturnedAt,
                AffectedAt = p.AffectedAt, WorkIssue = p.WorkIssue };
        }).ToArray();
        var latest = history.LastOrDefault();
        var unresolved = revisions.SelectMany(p => p.PayOsTransactions).Where(PayOsService.IsUnresolved).OrderByDescending(t => t.CreatedAt).ThenByDescending(t => t.Id).FirstOrDefault();
        if (latest != null && unresolved != null)
            latest = latest with { PayOs = new PayOsAttemptView(unresolved.OrderCode, unresolved.PaymentLinkId, PayOsService.DisplayStatus(unresolved, clock.GetUtcNow()), unresolved.ExpiresAt,
                unresolved.Status == "PENDING" && unresolved.ExpiresAt > clock.GetUtcNow() ? unresolved.CheckoutUrl : null,
                unresolved.Status == "PENDING" && unresolved.ExpiresAt > clock.GetUtcNow() ? unresolved.QrCode : null,
                unresolved.CreatedAt, unresolved.AmountVnd) };
        return new(lead.ProcessingChannel, latest?.Revision ?? 0, latest, history.SkipLast(1).ToArray(), offices, payOs.IsConfigured,
            tariff, leadTime.Enabled, lead.ProcessingChannel, lead.ProcessingVersion,
            ChannelChangeBlock(lead, revisions) is null, latest == null ? null : lead.SiteVisitCompletedAt(latest.Revision),
            CanComplete(lead, revisions.LastOrDefault(), revisions, serverNow), serverNow);
    }

    private static void RequireRevision(List<SiteVisitProposal> revisions, int? expected)
    {
        if (expected is null or < 0) throw new ValidationException("Số phiên bản dự kiến phải là số không âm.");
        if (expected != (revisions.LastOrDefault()?.Revision ?? 0)) throw new ConflictException("Vui lòng tải lại phiên bản hiện tại của lịch khảo sát.");
    }

    private static bool DeadlinePassed(SiteVisitProposal proposal, DateTimeOffset now) =>
        SiteVisitLeadTimePolicy.PaymentCutoff(proposal) is { } cutoff && now >= cutoff;

    private static SiteVisitProposal Latest(List<SiteVisitProposal> rows) => rows.LastOrDefault() ?? throw new ConflictException("Chưa có đề xuất.");
    private static string Required(string? value,int limit,string field) => Optional(value, limit) ?? throw new ValidationException($"Vui lòng nhập trường {field}.");
    private static string? Optional(string? value,int limit)
    {
        if (value?.Length > limit || value?.Contains('\0') == true) throw new ValidationException("Nội dung hoặc độ dài không hợp lệ.");
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}
