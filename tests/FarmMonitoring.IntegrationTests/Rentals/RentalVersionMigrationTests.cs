using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

[Collection("PostgreSQL Auth")]
public sealed class RentalVersionMigrationTests
{
    private const string Baseline = "20261222153133_TrimUnusedEntityFields";

    [Fact]
    public async Task Links_only_verified_history_and_preserves_legacy_http_reads()
    {
        await using var factory = new ApiFactory { InitialMigration = Baseline, SeedAccountDomain = "example.test" };
        await factory.InitializeAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var admin = await db.Users.SingleAsync(x => x.Email == factory.SeedAdminEmail);
        var owner = await db.Users.SingleAsync(x => x.Email == factory.SeedOwnerEmail);
        var engineer = await db.Users.SingleAsync(x => x.Email == factory.SeedEngineerEmail);
        for (var i = 1; i <= 3; i++)
            await MigrationCheckpoint.InsertLegacyRentalTermsAsync(db, $"Company {i}", $"Điều 1. Phạm vi\nNội dung {i}", admin.Id);

        var first = await SeedAsync(1, 10000);
        var second = await SeedAsync(3, 0);
        await SeedAsync(2, 0, revoked: true);
        await SeedAsync(2, 0, badHash: true);
        await SeedAsync(2, 0, missingDocument: true);
        var before = await HistoryAsync(db);
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync("LinkRentalTermsAndDepositPolicies");
        Assert.Equal(before, await HistoryAsync(db));
        Assert.False(await db.Set<ElectronicRental>().AnyAsync(r => r.ActivatedAt != null));
        Assert.True(await db.Set<ElectronicRental>().AnyAsync(r => r.Id == second.Id &&
            r.AcceptanceId != null && r.BalanceVerifiedAt != null));
        Assert.Equal(new int?[] { 1, 3, null, null, null }, await db.Set<RentalDeposit>()
            .OrderBy(x => x.HoldId).Select(x => x.TermsVersionId).ToArrayAsync());
        Assert.Equal(new int?[] { 1, null, 1 }, await db.Set<RentalTermsVersion>()
            .OrderBy(x => x.Id).Select(x => x.DepositPolicyVersionId).ToArrayAsync());

        using var client = factory.CreateApiClient();
        var login = await client.PostAsJsonAsync("/api/auth/login", new { email = admin.Email, password = "Test-password-123!" });
        var token = (await login.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("accessToken");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.GetString());
        const string root = "/api/electronic-rentals";
        var terms = (await client.GetFromJsonAsync<JsonElement>(root + "/terms")).GetProperty("data");
        Assert.Equal("Company 3", terms.GetProperty("company").GetString());
        Assert.False(terms.TryGetProperty("depositPolicyVersionId", out _));
        Assert.Equal(3000, terms.GetProperty("rateBps").GetInt32());
        var history = (await client.GetFromJsonAsync<JsonElement>(root + "/terms/history")).GetProperty("data");
        Assert.Equal(new int?[] { 3000, null, 3000 }, history.EnumerateArray().Select(item =>
            item.TryGetProperty("rateBps", out var rate) && rate.ValueKind == JsonValueKind.Number ? (int?)rate.GetInt32() : null));
        var unknown = (await client.GetFromJsonAsync<JsonElement>(root + "/terms/2")).GetProperty("data");
        Assert.False(unknown.TryGetProperty("rateBps", out var oldRate) && oldRate.ValueKind == JsonValueKind.Number);
        foreach (var rental in new[] { first, second })
        {
            var path = $"{root}/{rental.Id}";
            var view = (await client.GetFromJsonAsync<JsonElement>(path)).GetProperty("data");
            var doc = Assert.Single(rental.Documents);
            Assert.Equal(doc.TermsVersionId, view.GetProperty("document").GetProperty("termsVersionId").GetInt32());
            Assert.False(view.TryGetProperty("activatedAt", out var activation) && activation.ValueKind != JsonValueKind.Null);
            Assert.Equal(rental.BalanceVnd, view.GetProperty("balanceVnd").GetInt64());
            Assert.Equal(doc.Pdf, await client.GetByteArrayAsync(path + "/documents/1"));
            Assert.Equal(doc.ConfirmationPdf, await client.GetByteArrayAsync(path + "/documents/1?confirmation=true"));
        }

        await migrator.MigrateAsync(Baseline);
        Assert.Equal(before, await HistoryAsync(db));

        // Reapply the link migration and publish against the same paid, signed historical records.
        await migrator.MigrateAsync("LinkRentalTermsAndDepositPolicies");
        var linkedHistory = await PublishedHistoryAsync(db);
        var file = RentalTemplateDocx.Write(new("New company", "Address", "1234567890", "Representative",
            "admin@example.test", "Điều 1. Phạm vi\nNội dung mới.", 4000, false));
        var preview = await RentalTemplatePublicationTests.Preview(client, file);
        using var published = await RentalTemplatePublicationTests.Publish(client, file, preview, "Thay đổi tỷ lệ");
        published.EnsureSuccessStatusCode();
        Assert.Equal(2, await db.Set<RentalTermsVersion>().Where(t => t.Id == 4)
            .Select(t => t.DepositPolicyVersionId).SingleAsync());
        Assert.Equal(linkedHistory, await PublishedHistoryAsync(db));

        async Task<ElectronicRental> SeedAsync(int termsId, long fee, bool revoked = false, bool badHash = false, bool missingDocument = false)
        {
            var now = termsId == 1 ? DateTimeOffset.UtcNow.AddHours(-2) : DateTimeOffset.UtcNow;
            var farm = new Farm { Name = $"Farm {termsId}", IsActive = true, CreatedAt = now };
            db.Add(new UserFarm { Farm = farm, User = owner, CreatedAt = now });
            var lead = new Consultation { Farm = farm, Owner = owner, CustomerName = owner.FullName, Phone = "0900000000",
                Status = ConsultationStatus.COMPLETED, CreatedAt = now };
            var survey = new FarmSurvey { Consultation = lead, Engineer = engineer, Revision = 1, CreatedAt = now };
            var proposal = new DeviceProposal { Consultation = lead, Survey = survey, CreatedByUser = engineer,
                Revision = 1, Status = ProposalStatus.DEPOSIT_CONFIRMED, CreatedAt = now };
            var hold = new RentalStockHold { Proposal = proposal, Status = RentalStockHoldStatus.Confirmed, CreatedAt = now };
            db.Add(hold);
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO rental_deposits (hold_id, policy_version_id, rate_bps, rental_vnd, crop_flex_fee_vnd,
                    deposit_vnd, initial_payment_vnd, remaining_vnd, created_at)
                VALUES ({hold.Id}, 1, 3000, 200000, {fee}, 60000, {60000 + fee}, 140000, {now})
                """);
            var payment = new PayOsTransaction { PaymentType = "RENTAL_DEPOSIT", OrderCode = 100000 + hold.Id,
                RentalProposal = proposal, RentalStockHoldId = hold.Id, CreatedBy = admin.Id, AmountVnd = 60000 + fee,
                ProviderAmountVnd = 60000 + fee, CheckoutUrl = $"https://example.test/{hold.Id}", PaidAt = now,
                VerifiedAt = now, CreatedAt = now, ExpiresAt = now.AddDays(1), Status = "SUCCEEDED" };
            db.Add(payment);
            await db.SaveChangesAsync();
            var request = new InstallationRequest { Proposal = proposal, Farm = farm, Owner = owner,
                SubmittedByUser = engineer, SubmittedAt = now, Status = InstallationRequestStatus.APPROVED };
            InstallationAcceptance? acceptance = null;
            if (termsId == 3)
            {
                var job = new InstallationJob { InstallationRequest = request, TechnicianId = engineer.Id,
                    ScheduledAt = now, ScheduledEndAt = now.AddHours(1), Status = InstallationJobStatus.APPROVED, CreatedAt = now };
                var report = new InstallationReport { Job = job, Revision = 1, TechnicianId = engineer.Id,
                    CreatedAt = now, Approved = true };
                acceptance = new InstallationAcceptance { Job = job, Report = report, ReportRevision = 1,
                    OpenedAt = now, Outcome = InstallationAcceptanceOutcome.Accepted, DecidedAt = now, DecidedById = owner.Id };
                db.Add(acceptance);
                await db.SaveChangesAsync();
            }
            var content = $"Hồ sơ {hold.Id}, phiên bản điều khoản {termsId}, phí CropFlex {fee}.";
            var pdf = ElectronicRentalPdf.Generate("HỢP ĐỒNG THUÊ THIẾT BỊ", content);
            var hash = Convert.ToHexString(SHA256.HashData(pdf));
            var rental = new ElectronicRental { Request = request, AcceptanceId = acceptance?.Id,
                Proposal = proposal, DepositTransactionId = payment.Id,
                RentalVnd = 200000, DepositVnd = 60000, CropFlexVnd = fee, BalanceVnd = 140000,
                BalanceVerifiedAt = termsId == 3 ? now : null, CreatedAt = now,
                SnapshotJson = """{"farmName":"Fixture","address":"Test","customerName":"Owner","zones":[],"surveyZones":[]}""",
                Documents = missingDocument ? [] : [new RentalDocument { TermsVersionId = termsId, Version = 1, Content = content, Pdf = pdf,
                    Sha256 = badHash ? new string('0', 64) : hash,
                    PublishedAt = DateTimeOffset.UtcNow, RevokedAt = revoked ? DateTimeOffset.UtcNow : null,
                    AcceptedAt = revoked ? null : DateTimeOffset.UtcNow, AcceptedById = revoked ? null : owner.Id,
                    ConfirmationPdf = revoked ? null : ElectronicRentalPdf.Generate("XÁC NHẬN HỢP ĐỒNG ĐIỆN TỬ", hash) }] };
            db.Add(rental);
            await db.SaveChangesAsync();
            return rental;
        }
    }

    private static Task<string> PublishedHistoryAsync(AppDbContext db) => db.Database.SqlQueryRaw<string>("""
        SELECT jsonb_build_array(
            (SELECT jsonb_agg(d ORDER BY hold_id) FROM rental_deposits d),
            (SELECT jsonb_agg(t ORDER BY "Id") FROM rental_terms_versions t WHERE "Id" <= 3),
            (SELECT jsonb_agg(p ORDER BY id) FROM rental_deposit_policy_versions p WHERE id = 1),
            (SELECT jsonb_agg(p ORDER BY "Id") FROM payos_transactions p),
            (SELECT jsonb_agg(r ORDER BY id) FROM electronic_rentals r),
            (SELECT jsonb_agg(v ORDER BY "Id") FROM rental_documents v)
        )::text AS "Value"
        """).SingleAsync();

    // Compare every original column, including binary documents, transaction URLs and JSON snapshots.
    private static Task<string> HistoryAsync(AppDbContext db) => db.Database.SqlQueryRaw<string>("""
        SELECT jsonb_build_array(
            (SELECT jsonb_agg(to_jsonb(d) - 'terms_version_id' ORDER BY hold_id) FROM rental_deposits d),
            (SELECT jsonb_agg(to_jsonb(t) - 'deposit_policy_version_id' ORDER BY "Id") FROM rental_terms_versions t),
            (SELECT jsonb_agg(p ORDER BY id) FROM rental_deposit_policy_versions p),
            (SELECT jsonb_agg(p ORDER BY "Id") FROM payos_transactions p),
            (SELECT jsonb_agg(r ORDER BY id) FROM electronic_rentals r),
            (SELECT jsonb_agg(v ORDER BY "Id") FROM rental_documents v)
        )::text AS "Value"
        """).SingleAsync();
}
