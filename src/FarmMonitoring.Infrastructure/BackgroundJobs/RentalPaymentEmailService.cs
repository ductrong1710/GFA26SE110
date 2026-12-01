using System.Globalization;
using System.Net.Mail;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Alerts;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.BackgroundJobs;

public sealed class RentalPaymentEmailService(AppDbContext db, IEmailSender sender,
    EmailDeliverySettings settings, TimeProvider clock) : IRentalPaymentEmailService
{
    private const string Failed = "Máy chủ email từ chối yêu cầu gửi. Có thể thử lại khi link còn hiệu lực.";
    private const string Uncertain = "Chưa xác định được máy chủ email đã tiếp nhận hay chưa. Gửi lại có thể tạo email trùng.";

    public async Task<RentalEmailOverview> GetAsync(int consultationId, int proposalId, CancellationToken ct)
    {
        var state = await ReadAsync(consultationId, proposalId, ct);
        var now = clock.GetUtcNow();
        var history = await (from attempt in db.Set<RentalPaymentEmail>().AsNoTracking()
                             join tx in db.Set<PayOsTransaction>() on attempt.PayOsTransactionId equals tx.Id
                             join admin in db.Users on attempt.AdminId equals admin.Id
                             where tx.RentalProposalId == proposalId && tx.PaymentType == "RENTAL_DEPOSIT"
                             orderby attempt.Id descending
                             select new { Attempt = attempt, tx.OrderCode, admin.FullName }).ToArrayAsync(ct);
        var mapped = history.Select(x => View(x.Attempt, x.OrderCode, x.FullName, now)).ToArray();
        var latest = mapped.FirstOrDefault(x => x.OrderCode == state.Order?.OrderCode);
        var reason = DisabledReason(state, now) ?? (latest?.Status == "SENDING" ? "Yêu cầu gửi đang được xử lý." : null);
        return new(state.Email, reason is null, reason, latest?.Status ?? "NOT_SENT",
            mapped.Count(x => x.OrderCode == state.Order?.OrderCode && x.Status == "SENT"), latest, mapped);
    }

    public async Task<RentalEmailAttempt> SendAsync(int consultationId, int proposalId, int adminId,
        SendRentalPaymentEmail request, CancellationToken ct)
    {
        if (request.OrderCode <= 0 || request.RequestId == Guid.Empty)
            throw new BusinessRuleException("Thiếu mã giao dịch hoặc mã yêu cầu gửi email.");

        RentalPaymentEmail attempt;
        PaymentEmailState state;
        string adminName;
        await using (var transaction = await db.Database.BeginTransactionAsync(ct))
        {
            _ = await db.Consultations.FromSqlInterpolated($"SELECT * FROM consultations WHERE id = {consultationId} FOR UPDATE")
                .SingleOrDefaultAsync(ct) ?? throw new NotFoundException("Không tìm thấy hồ sơ tư vấn.");
            state = await ReadAsync(consultationId, proposalId, ct);
            var now = clock.GetUtcNow();
            if (state.Order?.OrderCode != request.OrderCode)
                throw new ConflictException("Giao dịch đã thay đổi. Hãy tải lại trước khi gửi email.");
            var order = state.Order!;
            adminName = await db.Users.Where(x => x.Id == adminId).Select(x => x.FullName).SingleAsync(ct);
            var attempts = db.Set<RentalPaymentEmail>().Where(x => x.PayOsTransactionId == order.Id);
            var previous = await attempts.SingleOrDefaultAsync(x => x.RequestId == request.RequestId, ct);
            if (previous is not null)
                return View(previous, order.OrderCode, adminName, now);
            if (DisabledReason(state, now) is { } reason)
                throw new ConflictException(reason);

            var latest = await attempts.OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);
            if (latest?.Id != request.ExpectedLastAttemptId)
                throw new ConflictException("Lịch sử gửi đã thay đổi. Hãy tải lại trước khi gửi email.");
            var status = latest is null ? null : ViewStatus(latest, now);
            if (status == "SENDING")
                throw new ConflictException("Giao dịch đang có yêu cầu gửi email.");
            if (status == "UNKNOWN" && !request.ConfirmUncertain)
                throw new ConflictException(Uncertain);

            attempt = new RentalPaymentEmail { PayOsTransactionId = order.Id, RequestId = request.RequestId, Recipient = state.Email!,
                AdminId = adminId, RequestedAt = now, ResolveAfter = now.AddSeconds(settings.TimeoutSeconds + 30) };
            db.Add(attempt);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(settings.TimeoutSeconds));
        try
        {
            await sender.SendAsync(new EmailMessage(attempt.Id, attempt.Recipient,
                $"Thông báo thanh toán đặt cọc thuê thiết bị – Hồ sơ #{consultationId}",
                Body(state, consultationId), "rental-payment-email"), timeout.Token);
            attempt.Status = "SENT";
            attempt.SentAt = clock.GetUtcNow();
        }
        catch (SmtpException ex) when ((int)ex.StatusCode is >= 400 and <= 599)
        {
            attempt.Status = "FAILED";
            attempt.Error = Failed;
        }
        catch (Exception)
        {
            attempt.Status = "UNKNOWN";
            attempt.Error = Uncertain;
        }
        await db.SaveChangesAsync(CancellationToken.None);
        return View(attempt, request.OrderCode, adminName, clock.GetUtcNow());
    }

    private async Task<PaymentEmailState> ReadAsync(int consultationId, int proposalId, CancellationToken ct)
    {
        var source = await db.DeviceProposals.AsNoTracking()
            .Where(x => x.Id == proposalId && x.ConsultationId == consultationId && x.SourceReportId != null && x.ApprovedRentalZonesJson != null)
            .Select(x => new { x.Status, x.DepositConfirmedAt, LeadStatus = x.Consultation.Status, x.Consultation.Email, x.Consultation.CustomerName })
            .SingleOrDefaultAsync(ct) ?? throw new NotFoundException("Không tìm thấy phương án thuê từ báo cáo đã duyệt.");
        var hold = await db.Set<RentalStockHold>().AsNoTracking().Where(x => x.DeviceProposalId == proposalId &&
            x.Status != RentalStockHoldStatus.Released).OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);
        var orders = db.Set<PayOsTransaction>().AsNoTracking()
            .Where(x => x.RentalProposalId == proposalId && x.PaymentType == "RENTAL_DEPOSIT");
        var order = hold is null ? null : await orders.Where(x => x.RentalStockHoldId == hold.Id).OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);
        var deposit = hold is null ? null : await db.Set<RentalDeposit>().AsNoTracking().SingleOrDefaultAsync(x => x.HoldId == hold.Id, ct);
        var blocked = await orders.AnyAsync(x => x.Status == "SUCCEEDED" || x.PaidAt != null ||
            x.Status == "RECONCILIATION_REQUIRED" || x.Status == "CREATING", ct);
        return new(source.Email, source.CustomerName, source.Status, source.LeadStatus,
            source.DepositConfirmedAt != null || blocked || await FarmMonitoring.Infrastructure.Persistence.Repositories.ConsultationRepository
                .SupersededPayments(db).AnyAsync(x => x.RentalProposal!.ConsultationId == consultationId, ct), hold?.Status, order, deposit);
    }

    private string? DisabledReason(PaymentEmailState state, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(state.Email)) return "Hồ sơ chưa có email khách hàng.";
        if (state.Email.Length > 254 || !MailAddress.TryCreate(state.Email, out var email) || email.Address != state.Email)
            return "Email khách hàng trong hồ sơ không hợp lệ.";
        if (!sender.IsConfigured) return "Cấu hình email chưa sẵn sàng.";
        if (state.ProposalStatus != ProposalStatus.WAITING_DEPOSIT || state.LeadStatus != ConsultationStatus.IN_PROGRESS ||
            state.Blocked || state.HoldStatus != RentalStockHoldStatus.Temporary || state.Deposit is null ||
            state.Order is not { Status: "PENDING", PaymentLinkId: not null } order || order.ExpiresAt <= now ||
            !Uri.TryCreate(order.CheckoutUrl, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            return "Chỉ gửi được link đặt cọc hiện tại, còn hiệu lực và đã xác minh.";
        return null;
    }

    private static string ViewStatus(RentalPaymentEmail row, DateTimeOffset now) =>
        row.Status == "SENDING" && row.ResolveAfter <= now ? "UNKNOWN" : row.Status;

    private static RentalEmailAttempt View(RentalPaymentEmail row, long orderCode, string admin, DateTimeOffset now)
    {
        var status = ViewStatus(row, now);
        return new(row.Id, orderCode, row.Recipient, admin, status, row.RequestedAt, row.SentAt, status == "UNKNOWN" ? Uncertain : row.Error);
    }

    private static string Body(PaymentEmailState state, int id)
    {
        var deposit = state.Deposit!;
        var order = state.Order!;
        var locale = CultureInfo.GetCultureInfo("vi-VN");
        string Money(long amount) => amount.ToString("N0", locale) + " VNĐ";
        return $"""
            Kính gửi Quý khách {state.CustomerName},

            Phương án thuê thiết bị IoT thuộc hồ sơ tư vấn #{id} của Quý khách đã được phê duyệt.

            Vui lòng thanh toán khoản đặt cọc và phí gói dịch vụ theo thông tin dưới đây:

            - Tổng tiền thuê thiết bị: {Money(deposit.RentalVnd)}.
            - Tỷ lệ đặt cọc: {(deposit.RateBps / 100m).ToString("0.##", locale)}%.
            - Tiền đặt cọc thuê thiết bị: {Money(deposit.DepositVnd)}.
            - Tổng phí gói CropFlex: {Money(deposit.CropFlexFeeVnd)}.
            - Tổng số tiền thanh toán lần đầu: {Money(deposit.InitialPaymentVnd)}.
            - Tiền thuê còn lại: {Money(deposit.RemainingVnd)}.

            Thanh toán ngay: {order.CheckoutUrl}

            Hạn thanh toán: {order.ExpiresAt.ToOffset(TimeSpan.FromHours(7)):dd/MM/yyyy HH:mm} (giờ Việt Nam).

            Sau khi thanh toán thành công, hệ thống sẽ ghi nhận khoản đặt cọc và công ty sẽ liên hệ để thực hiện các bước tiếp theo.

            Nếu cần hỗ trợ, vui lòng liên hệ bộ phận tư vấn.

            Trân trọng,
            Bộ phận dịch vụ khách hàng.
            """;
    }

    private sealed record PaymentEmailState(string? Email, string CustomerName, ProposalStatus ProposalStatus,
        ConsultationStatus LeadStatus, bool Blocked, RentalStockHoldStatus? HoldStatus, PayOsTransaction? Order, RentalDeposit? Deposit);
}