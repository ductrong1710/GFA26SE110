using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure;
using FarmMonitoring.Infrastructure.Persistence;
using FarmMonitoring.Infrastructure.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

[Collection("PostgreSQL Auth")]
public sealed class RentalTemplatePublicationTests
{
    private const string Terms = "/api/electronic-rentals/terms";
    private const string Policy = "/api/admin/rental-deposit-policies";
    private const string Reason = "Điều chỉnh theo mẫu mới";

    [Fact]
    public async Task Publication_rechecks_file_authorization_versions_and_history()
    {
        await using var factory = new ApiFactory { SeedAccountDomain = "example.test" };
        await factory.InitializeAsync();
        using var admin = await Login(factory, factory.SeedAdminEmail);
        using var owner = await Login(factory, factory.SeedOwnerEmail);
        using var guest = factory.CreateApiClient();
        var original = await Initialize(admin);
        var preview = await Preview(admin, original);
        var content = preview.Content;
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var actor = await db.Users.Where(u => u.Email == factory.SeedAdminEmail).Select(u => u.Id).SingleAsync();

        await Expect(HttpStatusCode.Unauthorized, Publish(guest, original, preview));
        await Expect(HttpStatusCode.Forbidden, Publish(owner, original, preview));
        var unchanged = await Data(await Publish(admin, original, preview));
        Assert.False(unchanged.GetProperty("published").GetBoolean());
        Assert.Single(await db.Set<RentalTermsVersion>().ToListAsync());

        var company = RentalTemplateDocx.Write(content with { Company = "Mới" });
        await Expect(HttpStatusCode.Conflict, Publish(admin, company, preview));
        await Expect(HttpStatusCode.BadRequest, Publish(admin, original, preview with { SourceSha256 = "" }));
        var removed = RentalTemplateDocx.Write(content with { Terms = "Điều 1. Phạm vi\nNội dung." });
        await Expect(HttpStatusCode.BadRequest, Publish(admin, removed, preview with
            { SourceSha256 = Convert.ToHexStringLower(SHA256.HashData(removed)) }));
        var next = await Preview(admin, company);
        await Expect(HttpStatusCode.Conflict, Publish(admin, company, next with { CurrentDepositPolicyVersionId = 999 }));
        var first = await Data(await Publish(admin, company, next));
        Assert.True(first.GetProperty("published").GetBoolean());
        Assert.Equal(2, first.GetProperty("termsVersionId").GetInt32());
        Assert.Equal(1, first.GetProperty("depositPolicyVersionId").GetInt32());
        await Expect(HttpStatusCode.Conflict, Publish(admin, company, next));

        var rate = RentalTemplateDocx.Write(next.Content with { RateBps = 4000 });
        var ratePreview = await Preview(admin, rate);
        Assert.Equal(new[] { "rateBps" }, ratePreview.ChangedFields);
        await Expect(HttpStatusCode.BadRequest, Publish(admin, rate, ratePreview));
        await Expect(HttpStatusCode.BadRequest, Publish(admin, rate, ratePreview, new string('a', 501)));
        var second = await Data(await Publish(admin, rate, ratePreview, Reason));
        Assert.Equal(3, second.GetProperty("termsVersionId").GetInt32());
        Assert.Equal(2, second.GetProperty("depositPolicyVersionId").GetInt32());
        await Expect(HttpStatusCode.Conflict, Publish(admin, rate, ratePreview, Reason));

        var all = ratePreview.Content with { RateBps = 4500, Company = "Lần cuối",
            Terms = content.Terms + "\n\nĐiều 20. Bổ sung\nNội dung bổ sung." };
        var bytes = RentalTemplateDocx.Write(all);
        var combined = await Preview(admin, bytes);
        await Data(await Publish(admin, bytes, combined, Reason));
        Assert.False((await Preview(admin, bytes)).HasChanges);
        var versions = await db.Set<RentalTermsVersion>().AsNoTracking().OrderBy(v => v.Id).ToArrayAsync();
        var policies = await db.Set<RentalDepositPolicyVersion>().OrderBy(v => v.Id).ToArrayAsync();
        Assert.Equal(new int?[] { 1, 1, 2, 3 }, versions.Select(v => v.DepositPolicyVersionId));
        Assert.Equal(new[] { 3000, 4000, 4500 }, policies.Select(p => p.RateBps));
        Assert.All(versions, v => Assert.Equal(actor, v.AuthorId));
        foreach (var p in policies.Skip(1))
        {
            Assert.Equal(actor, p.CreatedByUserId);
            Assert.Equal(Reason, p.ChangeReason);
            Assert.Equal(versions.Single(v => v.DepositPolicyVersionId == p.Id).CreatedAt, p.EffectiveAt);
        }
        var current = await Data(await admin.GetAsync(Terms));
        Assert.Equal(all.Company, current.GetProperty("company").GetString());
        Assert.Equal(all.Terms, current.GetProperty("terms").GetString());
        Assert.Equal(4, (await Data(await admin.GetAsync(Terms + "/history"))).GetArrayLength());
        Assert.Equal("Mới", (await Data(await admin.GetAsync(Terms + "/2"))).GetProperty("company").GetString());
        Assert.Equal(3, (await Data(await admin.GetAsync(Policy))).GetArrayLength());
        Assert.Equal(4500, (await Data(await admin.GetAsync(Policy + "/current"))).GetProperty("rateBps").GetInt32());
    }

    [Fact]
    public async Task Database_failures_roll_back_both_inserts()
    {
        await using var factory = new ApiFactory { SeedAccountDomain = "example.test" };
        await factory.InitializeAsync();
        using var admin = await Login(factory, factory.SeedAdminEmail);
        var initial = await Preview(admin, await Initialize(admin));
        var bytes = RentalTemplateDocx.Write(initial.Content with { RateBps = 4000 });
        var preview = await Preview(admin, bytes);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.ExecuteSqlRawAsync(
            "ALTER TABLE rental_deposit_policy_versions ADD CONSTRAINT fail_policy CHECK (rate_bps <> 4000)");
        await CheckFailure();
        await db.Database.ExecuteSqlRawAsync(
            "ALTER TABLE rental_deposit_policy_versions DROP CONSTRAINT fail_policy");
        await db.Database.ExecuteSqlRawAsync(
            "ALTER TABLE rental_terms_versions ADD CONSTRAINT fail_terms CHECK (false) NOT VALID");
        await CheckFailure();
        await db.Database.ExecuteSqlRawAsync("ALTER TABLE rental_terms_versions DROP CONSTRAINT fail_terms");
        await Data(await Publish(admin, bytes, preview, Reason));
        Assert.Equal(2, await db.Set<RentalDepositPolicyVersion>().CountAsync());
        Assert.Equal(2, await db.Set<RentalTermsVersion>().CountAsync());

        async Task CheckFailure()
        {
            await Expect(HttpStatusCode.InternalServerError, Publish(admin, bytes, preview, Reason));
            Assert.Single(await db.Set<RentalTermsVersion>().AsNoTracking().ToListAsync());
            Assert.Equal(3000, (await db.Set<RentalDepositPolicyVersion>().SingleAsync()).RateBps);
        }
    }

    [Fact]
    public async Task Two_admins_blocked_on_the_same_lock_produce_one_consistent_pair()
    {
        await using var factory = new ApiFactory { SeedAccountDomain = "example.test" };
        await factory.InitializeAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var second = await db.Users.SingleAsync(u => u.Email == "disabled@example.test");
        second.IsActive = true;
        await db.SaveChangesAsync();
        using var one = await Login(factory, factory.SeedAdminEmail);
        using var two = await Login(factory, second.Email);
        await RentalTemplateFixture.SeedAsync(factory);
        var initial = await Preview(one, await one.GetByteArrayAsync(Terms + "/import/template"));
        var a = RentalTemplateDocx.Write(initial.Content with { Company = "A", RateBps = 4000 });
        var b = RentalTemplateDocx.Write(initial.Content with { Company = "B", RateBps = 5000 });
        var pa = await Preview(one, a);
        var pb = await Preview(two, b);
        await using var gate = await db.Database.BeginTransactionAsync();
        var pinned = await RentalDepositPolicyRepository.LockTemplateAsync(db, default);
        Assert.Equal(initial.CurrentTermsVersionId, pinned.TermsId);
        var left = Publish(one, a, pa, Reason);
        var right = Publish(two, b, pb, Reason);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        while (await db.Database.SqlQueryRaw<int>("""
            SELECT count(*)::int AS "Value" FROM pg_locks
            WHERE locktype = 'advisory' AND NOT granted AND database =
                (SELECT oid FROM pg_database WHERE datname = current_database())
            """).SingleAsync(timeout.Token) < 2)
            await Task.Delay(40, timeout.Token);
        var stillPinned = await RentalDepositPolicyRepository.LockTemplateAsync(db, default);
        Assert.Equal(pinned.TermsId, stillPinned.TermsId);
        Assert.Equal(pinned.Policy.Id, stillPinned.Policy.Id);
        await gate.CommitAsync();
        using var first = await left;
        using var other = await right;
        Assert.Equal(new[] { HttpStatusCode.OK, HttpStatusCode.Conflict },
            new[] { first.StatusCode, other.StatusCode }.Order());
        var version = await db.Set<RentalTermsVersion>().SingleAsync(v => v.Id != 1);
        var policy = await db.Set<RentalDepositPolicyVersion>().SingleAsync(p => p.Id != 1);
        Assert.Equal(first.IsSuccessStatusCode ? "A" : "B", version.Company);
        Assert.Equal(first.IsSuccessStatusCode ? 4000 : 5000, policy.RateBps);
        Assert.Equal(other.IsSuccessStatusCode, version.AuthorId == second.Id);
        Assert.Equal(version.AuthorId, policy.CreatedByUserId);
        Assert.Equal(policy.Id, version.DepositPolicyVersionId);
    }

    private static async Task<byte[]> Initialize(HttpClient admin)
    {
        var blank = await admin.GetByteArrayAsync(Terms + "/import/template");
        using var invalid = new MultipartFormDataContent();
        invalid.Add(new ByteArrayContent(blank), "file", "empty.docx");
        await Expect(HttpStatusCode.BadRequest, admin.PostAsync(Terms + "/import/preview", invalid));
        var input = await Data(await admin.GetAsync(Terms + "/template"));
        var policy = await Data(await admin.GetAsync(Policy + "/current"));
        var file = RentalTemplateDocx.Write(new("Fixture", "Địa chỉ", "1234567890", "Đại diện",
            "admin@example.test", input.GetString()!.Trim(), policy.GetProperty("rateBps").GetInt32(), true));
        var preview = await Preview(admin, file);
        Assert.Equal(0, preview.CurrentTermsVersionId);
        Assert.Empty((await Data(await admin.GetAsync(Terms + "/history"))).EnumerateArray());
        await Data(await Publish(admin, file, preview));
        await Expect(HttpStatusCode.Conflict, Publish(admin, file, preview));
        return await admin.GetByteArrayAsync(Terms + "/import/template");
    }

    private static async Task<HttpClient> Login(ApiFactory factory, string email)
    {
        var client = factory.CreateApiClient();
        var session = await Data(await client.PostAsJsonAsync("/api/auth/login", new { email, password = "Test-password-123!" }));
        client.DefaultRequestHeaders.Authorization = new("Bearer", session.GetProperty("accessToken").GetString());
        return client;
    }

    private static async Task<JsonElement> Data(HttpResponseMessage response)
    {
        using (response)
        {
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        }
    }

    private static async Task Expect(HttpStatusCode status, Task<HttpResponseMessage> request)
    {
        using var response = await request;
        Assert.Equal(status, response.StatusCode);
    }

    internal static async Task<ElectronicRentalRepository.TemplatePreview> Preview(HttpClient client, byte[] bytes)
    {
        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(bytes), "file", "preview.docx");
        var data = await Data(await client.PostAsync(Terms + "/import/preview", form));
        return data.Deserialize<ElectronicRentalRepository.TemplatePreview>(JsonSerializerOptions.Web)!;
    }

    internal static async Task<HttpResponseMessage> Publish(HttpClient client, byte[] bytes,
        ElectronicRentalRepository.TemplatePreview preview, string? reason = null)
    {
        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(bytes), "file", "publish.docx");
        form.Add(new StringContent(preview.SourceSha256), "sourceSha256");
        form.Add(new StringContent(preview.CurrentTermsVersionId.ToString()), "expectedTermsVersionId");
        form.Add(new StringContent(preview.CurrentDepositPolicyVersionId.ToString()), "expectedDepositPolicyVersionId");
        if (reason != null) form.Add(new StringContent(reason), "changeReason");
        return await client.PostAsync(Terms + "/import/publish", form);
    }
}
