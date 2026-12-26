using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

internal static class ElectronicRentalFlow
{
    internal static async Task<string> AppendixDemonstrationPrefixAsync(AppDbContext db, int rentalId, CancellationToken ct)
    {
        var demonstration = await db.Set<RentalDocument>().AnyAsync(
            row => row.ElectronicRentalId == rentalId && row.AcceptedAt != null && row.RevokedAt == null &&
                row.Content.StartsWith(ElectronicRentalPdf.DemonstrationNotice), ct);
        return demonstration ? ElectronicRentalPdf.DemonstrationNotice + "\n\n" : "";
    }

    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    internal static async Task<ElectronicRental?> EnsureAsync(AppDbContext db, DeviceProposal proposal,
        DateTimeOffset now, CancellationToken ct)
    {
        var existing = await db.Set<ElectronicRental>().SingleOrDefaultAsync(x => x.ProposalId == proposal.Id, ct);
        if (existing is not null) return existing;
        if (proposal.SourceReportId is not int reportId || proposal.ApprovedRentalZonesJson is null ||
            proposal.Status is not (ProposalStatus.DEPOSIT_CONFIRMED or ProposalStatus.SUBMITTED)) return null;
        var report = await db.Set<OnlineConsultationReport>().AsNoTracking().SingleOrDefaultAsync(x =>
            x.Id == reportId && x.ConsultationId == proposal.ConsultationId && x.Revision == proposal.SourceReportRevision &&
            x.Status == OnlineReportStatus.Approved, ct);
        if (report is null || await DepositBlockedAsync(db, proposal.Id, proposal.ConsultationId, ct)) return null;

        var receipts = await (from payment in db.Set<PayOsTransaction>()
                              join hold in db.Set<RentalStockHold>() on payment.RentalStockHoldId equals (int?)hold.Id
                              join deposit in db.Set<RentalDeposit>() on hold.Id equals deposit.HoldId
                              where payment.RentalProposalId == proposal.Id && payment.PaymentType == "RENTAL_DEPOSIT" &&
                                  payment.Status == "SUCCEEDED" && payment.PaidAt != null && payment.VerifiedAt != null &&
                                  hold.DeviceProposalId == proposal.Id && hold.Status == RentalStockHoldStatus.Confirmed &&
                                  payment.AmountVnd == deposit.InitialPaymentVnd && payment.ProviderAmountVnd == payment.AmountVnd &&
                                  deposit.DepositVnd + deposit.CropFlexFeeVnd == deposit.InitialPaymentVnd &&
                                  deposit.RentalVnd - deposit.DepositVnd == deposit.RemainingVnd && deposit.RemainingVnd >= 0
                              orderby payment.Id
                              select new { payment.Id, deposit.RentalVnd, deposit.DepositVnd,
                                  deposit.CropFlexFeeVnd, deposit.RemainingVnd }).Take(2).ToArrayAsync(ct);
        if (receipts.Length != 1) return null;
        var receipt = receipts[0];
        var source = ConsultationRepository.ReadContent(report);
        var customer = await db.Consultations.Where(x => x.Id == proposal.ConsultationId)
            .Select(x => new { x.CustomerName, x.Email }).SingleAsync(ct);
        var zones = JsonSerializer.Deserialize<ApprovedRentalZone[]>(proposal.ApprovedRentalZonesJson, Json) ?? [];
        var farm = proposal.ApprovedRentalFarmJson is { } farmJson
            ? JsonSerializer.Deserialize<ApprovedRentalFarm>(farmJson, Json) : null;
        if (zones.Length == 0 || zones.Any(x => x.RentalMonths is null or < 1 or > 12) ||
            (proposal.ApprovedRentalFarmJson is not null && farm is null) ||
            zones.Sum(x => x.RentalTotalVnd) + (farm?.RentalTotalVnd ?? 0) != receipt.RentalVnd ||
            zones.Sum(x => x.CropFlexFeeVnd) != receipt.CropFlexFeeVnd)
            return null;
        var rental = new ElectronicRental
        {
            ProposalId = proposal.Id, DepositTransactionId = receipt.Id, RentalVnd = receipt.RentalVnd,
            DepositVnd = receipt.DepositVnd, CropFlexVnd = receipt.CropFlexFeeVnd, BalanceVnd = receipt.RemainingVnd,
            CreatedAt = now,
            SnapshotJson = JsonSerializer.Serialize(new
            {
                source.FarmName, source.Address, source.Latitude, source.Longitude, source.Boundary, customer.CustomerName, customer.Email, Zones = zones, FarmEquipment = farm,
                SurveyZones = source.Zones.Select(x => new { x.Key, x.Crop, x.DeclaredAreaHa, x.PolygonAreaM2, x.Boundary })
            }, Json)
        };
        db.Add(rental);
        return rental;
    }

    internal static async Task<bool> DepositBlockedAsync(AppDbContext db, int proposalId, int consultationId, CancellationToken ct) =>
        await db.Set<PayOsTransaction>().AnyAsync(x => x.RentalProposalId == proposalId &&
            (x.Status == "RECONCILIATION_REQUIRED" || x.Status == "PENDING" || x.Status == "CREATING"), ct) ||
        await ConsultationRepository.SupersededPayments(db).AnyAsync(x => x.RentalProposal!.ConsultationId == consultationId, ct);

    internal static async Task<bool> HasVerifiedDepositAsync(AppDbContext db, ElectronicRental rental, CancellationToken ct) =>
        !await DepositBlockedAsync(db, rental.ProposalId, rental.Proposal.ConsultationId, ct) &&
        await db.Set<PayOsTransaction>().AnyAsync(x => x.Id == rental.DepositTransactionId &&
            x.RentalProposalId == rental.ProposalId && x.PaymentType == "RENTAL_DEPOSIT" && x.Status == "SUCCEEDED" &&
            x.PaidAt != null && x.VerifiedAt != null && x.AmountVnd == rental.DepositVnd + rental.CropFlexVnd &&
            x.ProviderAmountVnd == x.AmountVnd && db.Set<RentalStockHold>().Any(h => h.Id == x.RentalStockHoldId &&
                h.DeviceProposalId == rental.ProposalId && h.Status == RentalStockHoldStatus.Confirmed), ct);

    internal static async Task<ElectronicRental?> ByRequestAsync(AppDbContext db, int requestId, CancellationToken ct) =>
        await db.Set<ElectronicRental>().Include(x => x.Documents)
            .SingleOrDefaultAsync(x => x.RequestId == requestId, ct);

    internal static bool IsSigned(ElectronicRental? rental) =>
        rental?.Documents.Where(x => x.RevokedAt == null).MaxBy(x => x.Version)?.AcceptedAt is not null;

    internal static async Task RequireSignedAsync(AppDbContext db, int requestId, CancellationToken ct)
    {
        if (!IsSigned(await ByRequestAsync(db, requestId, ct)))
            throw new ConflictException("Khách hàng cần xác nhận hợp đồng điện tử trước khi phân công kỹ thuật viên.");
    }
}
