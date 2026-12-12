using System.Globalization;
using System.Net.Mail;
using System.Net;
using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Alerts;
using FarmMonitoring.Application.Features.Consultations;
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
    private static readonly Guid ReceiptRequest = new("74bb5375-e5f3-43d0-9dc8-a0bc5ac4c10a");
    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");
    private static string Money(decimal amount) => amount.ToString("N0", Vietnamese) + " đ";

    internal static void QueueReceipt(AppDbContext db, PayOsTransaction order, string? recipient, DateTimeOffset now)
    {
        if (!ValidEmail(recipient)) return;
        db.Add(new RentalPaymentEmail
        {
            PayOsTransactionId = order.Id, RequestId = ReceiptRequest, Recipient = recipient!,
            AdminId = order.CreatedBy, RequestedAt = now, ResolveAfter = now, Status = "QUEUED"
        });
    }

    public async Task DeliverReceiptsAsync(CancellationToken ct)
    {
        if (!sender.IsConfigured) return;
        var receipts = db.Set<RentalPaymentEmail>().Where(x => x.RequestId == ReceiptRequest);
        var now = clock.GetUtcNow();
        await receipts.Where(x => x.Status == "SENDING" && x.ResolveAfter <= now)
            .ExecuteUpdateAsync(x => x.SetProperty(row => row.Status, "UNKNOWN").SetProperty(row => row.Error, Uncertain), ct);
        var pending = await receipts.AsNoTracking().Where(x => x.Status == "QUEUED")
            .OrderBy(x => x.Id).Take(settings.BatchSize).ToArrayAsync(ct);
        foreach (var receipt in pending)
        {
            var updated = await receipts.Where(x => x.Id == receipt.Id && x.Status == "QUEUED")
                .ExecuteUpdateAsync(x => x.SetProperty(row => row.Status, "SENDING")
                    .SetProperty(row => row.ResolveAfter, clock.GetUtcNow().AddSeconds(settings.TimeoutSeconds + 30)), ct);
            if (updated == 0) continue;
            var payment = await db.Set<PayOsTransaction>().AsNoTracking().Where(x => x.Id == receipt.PayOsTransactionId && x.Status == "SUCCEEDED")
                .Select(x => new { x.AmountVnd, x.OrderCode, x.PaidAt, x.RentalProposalId }).SingleAsync(ct);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(settings.TimeoutSeconds));
            var status = "SENT";
            string? error = null;
            try
            {
                await sender.SendAsync(new(receipt.Id, receipt.Recipient, "SmartFarm – Xác nhận thanh toán đặt cọc",
                    $"SmartFarm đã nhận {Money(payment.AmountVnd)} cho phương án PA-{payment.RentalProposalId:D6}.\n" +
                    $"Mã giao dịch: {payment.OrderCode}.\nThời gian: {payment.PaidAt?.ToOffset(TimeSpan.FromHours(7)):dd/MM/yyyy HH:mm} (giờ Việt Nam).\n\n" +
                    "Thiết bị đã được xác nhận giữ. SmartFarm sẽ tiếp tục xử lý tài khoản FarmOwner và lịch lắp đặt.",
                    "rental-deposit-receipt"), timeout.Token);
            }
            catch (SmtpException ex) when ((int)ex.StatusCode is >= 400 and <= 599) { status = "FAILED"; error = Failed; }
            catch (Exception) { status = "UNKNOWN"; error = Uncertain; }
            var finished = clock.GetUtcNow();
            await receipts.Where(x => x.Id == receipt.Id && x.Status == "SENDING")
                .ExecuteUpdateAsync(x => x.SetProperty(row => row.Status, status).SetProperty(row => row.Error, error)
                    .SetProperty(row => row.SentAt, status == "SENT" ? finished : (DateTimeOffset?)null), CancellationToken.None);
        }
    }

    public async Task DeliverMissedFarmCheckoutEmailsAsync(CancellationToken ct)
    {
        if (!sender.IsConfigured) return;
        var now = clock.GetUtcNow();
        var orders = await db.Set<PayOsTransaction>().AsNoTracking()
            .Where(x => x.PaymentType == "RENTAL_DEPOSIT" && x.Status == "PENDING" && x.PaymentLinkId != null &&
                x.CheckoutUrl != "" && x.ExpiresAt > now && x.RentalProposal != null &&
                x.RentalProposal.ApprovedRentalFarmJson != null && x.RentalProposal.Status == ProposalStatus.WAITING_DEPOSIT &&
                x.RentalProposal.Consultation.Email != null && x.RentalProposal.Consultation.Email != "" &&
                !db.Set<RentalPaymentEmail>().Any(mail => mail.PayOsTransactionId == x.Id))
            .OrderBy(x => x.Id).Take(settings.BatchSize)
            .Select(x => new { x.OrderCode, x.CreatedBy, x.PublicStatusToken, x.RentalProposalId, x.RentalProposal!.ConsultationId })
            .ToArrayAsync(ct);
        foreach (var order in orders)
        {
            if (order.PublicStatusToken is not { Length: >= 32 } token ||
                !Guid.TryParseExact(token[..32], "N", out var requestId)) continue;
            try
            {
                await SendAsync(order.ConsultationId, order.RentalProposalId!.Value, order.CreatedBy,
                    new(order.OrderCode, requestId, null), ct);
            }
            catch (ConflictException) { }
        }
    }

    public async Task<RentalEmailOverview> GetAsync(int consultationId, int proposalId, CancellationToken ct)
    {
        var state = await ReadAsync(consultationId, proposalId, ct);
        var now = clock.GetUtcNow();
        var history = await (from attempt in db.Set<RentalPaymentEmail>().AsNoTracking()
                             join tx in db.Set<PayOsTransaction>() on attempt.PayOsTransactionId equals tx.Id
                             join admin in db.Users on attempt.AdminId equals admin.Id
                             where tx.RentalProposalId == proposalId && tx.PaymentType == "RENTAL_DEPOSIT" && attempt.RequestId != ReceiptRequest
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
        if (request.OrderCode <= 0 || request.RequestId == Guid.Empty || request.RequestId == ReceiptRequest)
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
            var attempts = db.Set<RentalPaymentEmail>().Where(x => x.PayOsTransactionId == order.Id && x.RequestId != ReceiptRequest);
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
                Body(state, consultationId), "rental-payment-email", HtmlBody(state, proposalId)), timeout.Token);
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
            .Select(x => new { x.Status, x.DepositConfirmedAt, LeadStatus = x.Consultation.Status, x.Consultation.Email, x.Consultation.CustomerName,
                x.ApprovedRentalFarmJson, x.ApprovedRentalZonesJson, x.Survey.FarmName })
            .SingleOrDefaultAsync(ct) ?? throw new NotFoundException("Không tìm thấy phương án thuê từ báo cáo đã duyệt.");
        var hold = await db.Set<RentalStockHold>().AsNoTracking().Where(x => x.DeviceProposalId == proposalId &&
            x.Status != RentalStockHoldStatus.Released).OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);
        var orders = db.Set<PayOsTransaction>().AsNoTracking()
            .Where(x => x.RentalProposalId == proposalId && x.PaymentType == "RENTAL_DEPOSIT");
        var order = hold is null ? null : await orders.Where(x => x.RentalStockHoldId == hold.Id).OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);
        var deposit = hold is null ? null : await db.Set<RentalDeposit>().AsNoTracking().SingleOrDefaultAsync(x => x.HoldId == hold.Id, ct);
        var blocked = await orders.AnyAsync(x => x.Status == "SUCCEEDED" || x.PaidAt != null ||
            x.Status == "RECONCILIATION_REQUIRED" || x.Status == "CREATING", ct);
        return new(source.Email, source.CustomerName, source.FarmName, source.Status, source.LeadStatus,
            source.DepositConfirmedAt != null || blocked || await FarmMonitoring.Infrastructure.Persistence.Repositories.ConsultationRepository
                .SupersededPayments(db).AnyAsync(x => x.RentalProposal!.ConsultationId == consultationId, ct), hold?.Status, order, deposit,
            source.ApprovedRentalFarmJson is { } farm ? JsonSerializer.Deserialize<ApprovedRentalFarm>(farm, JsonOptions) : null,
            JsonSerializer.Deserialize<ApprovedRentalZone[]>(source.ApprovedRentalZonesJson!, JsonOptions) ?? []);
    }

    private string? DisabledReason(PaymentEmailState state, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(state.Email)) return "Hồ sơ chưa có email khách hàng.";
        if (!ValidEmail(state.Email))
            return "Email khách hàng trong hồ sơ không hợp lệ.";
        if (!sender.IsConfigured) return "Cấu hình email chưa sẵn sàng.";
        if (state.ProposalStatus != ProposalStatus.WAITING_DEPOSIT || state.LeadStatus != ConsultationStatus.IN_PROGRESS ||
            state.Blocked || state.HoldStatus != RentalStockHoldStatus.Temporary || state.Deposit is null ||
            state.Order is not { Status: "PENDING", PaymentLinkId: not null } order || order.ExpiresAt <= now ||
            !Uri.TryCreate(order.CheckoutUrl, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            return "Chỉ gửi được link đặt cọc hiện tại, còn hiệu lực và đã xác minh.";
        return null;
    }

    private static bool ValidEmail(string? address) =>
        address is { Length: > 0 and <= 254 } && MailAddress.TryCreate(address, out var email) && email.Address == address;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private static IEnumerable<(string Name, int? Months, IReadOnlyList<ApprovedRentalDevice> Devices)> Groups(PaymentEmailState state)
    {
        if (state.Farm is { } farm) yield return ("Thiết bị dùng chung toàn Farm", farm.RentalMonths, farm.Devices);
        foreach (var zone in state.Zones) yield return (zone.Name, zone.RentalMonths, zone.Devices);
    }

    private static string HtmlBody(PaymentEmailState state, int proposalId)
    {
        var deposit = state.Deposit!;
        var order = state.Order!;
        var groups = string.Concat(Groups(state).Select(group =>
            $"<h3>{WebUtility.HtmlEncode(group.Name)}</h3><table width='100%' cellpadding='8' style='border-collapse:collapse'>" +
            "<tr style='background:#edf5f0'><th align='left'>Thiết bị</th><th>Số lượng</th><th>Giá/tháng</th><th>Thời hạn</th><th>Thành tiền</th></tr>" +
            string.Concat(group.Devices.Select(device =>
                $"<tr><td>{WebUtility.HtmlEncode(device.Snapshot.ProductName ?? device.Snapshot.Sku)}</td><td align='center'>{device.Snapshot.Quantity}</td>" +
                $"<td>{Money(device.Snapshot.MonthlyRentVnd ?? 0)}</td><td>{group.Months} tháng</td><td>{Money(device.TermTotalVnd)}</td></tr>")) +
            $"</table><p>Tổng nhóm: <strong>{Money(group.Devices.Sum(device => device.TermTotalVnd))}</strong></p>"));
        var cropFlexFee = deposit.CropFlexFeeVnd > 0 ? $"<br>Phí CropFlex: {Money(deposit.CropFlexFeeVnd)}" : "";
        return $"""
            <div style="max-width:720px;margin:auto;padding:24px;font-family:Arial,sans-serif;color:#18342b">
              <p><strong>SMARTFARM</strong></p><h2>Phương án thuê thiết bị của quý khách</h2>
              <p>Kính gửi {WebUtility.HtmlEncode(state.CustomerName)},</p>
              <p>Phương án <strong>PA-{proposalId:D6}</strong><br>Trang trại: {WebUtility.HtmlEncode(state.FarmName)}<br>Hạn thanh toán: {order.ExpiresAt.ToOffset(TimeSpan.FromHours(7)):dd/MM/yyyy HH:mm} (giờ Việt Nam).</p>
              {groups}
              <h3>Chi tiết thanh toán</h3>
              <p>Tổng tiền thuê: {Money(deposit.RentalVnd)}<br>Tổng giá trị phương án: {Money(deposit.RentalVnd + deposit.CropFlexFeeVnd)}<br>Đặt cọc thiết bị ({(deposit.RateBps / 100m).ToString("0.##", Vietnamese)}%): {Money(deposit.DepositVnd)}{cropFlexFee}</p>
              <p style="padding:16px;background:#edf5f0">Số tiền cần thanh toán <strong>{Money(deposit.InitialPaymentVnd)}</strong><br>Tiền thuê còn lại: {Money(deposit.RemainingVnd)}</p>
              <p><a href="{WebUtility.HtmlEncode(order.CheckoutUrl)}" style="display:inline-block;padding:12px 20px;background:#176346;color:white;text-decoration:none;border-radius:6px">Thanh toán đặt cọc</a></p>
            </div>
            """;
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
        static string Money(decimal amount) => amount.ToString("N0", Vietnamese) + " VNĐ";
        var deposit = state.Deposit!;
        var order = state.Order!;
        var devices = string.Join("\n", Groups(state).Select(group => group.Name + "\n" +
            string.Join("\n", group.Devices.Select(device => $"- {device.Snapshot.ProductName ?? device.Snapshot.Sku}: " +
                $"{device.Snapshot.Quantity} × {Money(device.Snapshot.MonthlyRentVnd ?? 0)}/tháng × {group.Months} tháng = {Money(device.TermTotalVnd)}"))));
        return $"""
            Kính gửi Quý khách {state.CustomerName},

            Phương án thuê thiết bị IoT thuộc hồ sơ tư vấn #{id} của Quý khách đã được phê duyệt.

            {devices}

            Vui lòng thanh toán khoản đặt cọc thuê thiết bị theo thông tin dưới đây:

            - Tổng tiền thuê thiết bị: {Money(deposit.RentalVnd)}.
            - Tỷ lệ đặt cọc: {(deposit.RateBps / 100m).ToString("0.##", Vietnamese)}%.
            - Tiền đặt cọc thuê thiết bị: {Money(deposit.DepositVnd)}.{(deposit.CropFlexFeeVnd > 0 ? $"{Environment.NewLine}- Phí CropFlex: {Money(deposit.CropFlexFeeVnd)}." : "")}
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

    private sealed record PaymentEmailState(string? Email, string CustomerName, string FarmName, ProposalStatus ProposalStatus,
        ConsultationStatus LeadStatus, bool Blocked, RentalStockHoldStatus? HoldStatus, PayOsTransaction? Order, RentalDeposit? Deposit,
        ApprovedRentalFarm? Farm, ApprovedRentalZone[] Zones);
}
