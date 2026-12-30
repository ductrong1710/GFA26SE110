using System.Net.Http.Json;
using System.Text.Json;
using FarmMonitoring.Application.Features.Rentals;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure;
using FarmMonitoring.Infrastructure.Persistence;
using FarmMonitoring.Infrastructure.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

internal static class RentalTemplateFixture
{
    public static async Task SeedAsync(ApiFactory factory)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await AddAsync(db, await db.Users.Where(u => u.Email == factory.SeedAdminEmail).Select(u => u.Id).SingleAsync());
    }

    public static async Task<RentalTermsVersion> AddAsync(AppDbContext db, int admin, int? rate = null)
    {
        var policy = await db.Set<RentalDepositPolicyVersion>().OrderByDescending(p => p.Id).FirstAsync();
        if (rate is int target && target != policy.RateBps)
        {
            policy = new RentalDepositPolicyVersion { Id = policy.Id + 1, CreatedByUserId = admin,
                EffectiveAt = DateTimeOffset.UtcNow, RateBps = target, ChangeReason = "Thiết lập hồ sơ kiểm thử" };
            db.Add(policy);
        }
        var repo = new ElectronicRentalRepository(db, TimeProvider.System);
        var terms = RentalTemplateDocx.BusinessTerms((await repo.TermsTemplateAsync(admin, default)).Trim());
        var version = new RentalTermsVersion { AuthorId = admin, CreatedAt = DateTimeOffset.UtcNow,
            Company = "SmartFarm", Address = "Địa điểm trình diễn, Cần Thơ", TaxId = "1234567890",
            Representative = "Đại diện trình diễn", Contact = "contract@example.test", Terms = terms,
            DepositPolicyVersionId = policy.Id, VideoPolicyVersion = RentalTermsVersion.FirstWeekVideoPolicy,
            NonPaymentForfeiture = RentalTermsContent.HasForfeiture(terms) };
        db.Add(version);
        await db.SaveChangesAsync();
        return version;
    }

    public static async Task<HttpResponseMessage> SubmitAsync(HttpClient admin, object input, int rate = 3000)
    {
        var json = JsonSerializer.SerializeToElement(input, JsonSerializerOptions.Web);
        var data = json.Deserialize<RentalTemplateData>(JsonSerializerOptions.Web)! with { RateBps = rate };
        var bytes = RentalTemplateDocx.Write(data);
        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(bytes), "file", "preview.docx");
        var response = await admin.PostAsync("/api/electronic-rentals/terms/import/preview", form);
        if (!response.IsSuccessStatusCode) return response;
        using (response)
        {
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            var preview = body.GetProperty("data").Deserialize<ElectronicRentalRepository.TemplatePreview>(JsonSerializerOptions.Web)!;
            if (json.TryGetProperty("expectedVersion", out var expected))
                preview = preview with { CurrentTermsVersionId = expected.GetInt32() };
            return await RentalTemplatePublicationTests.Publish(admin, bytes, preview, "Kiểm thử thay đổi mẫu");
        }
    }

    public static async Task<int> ChangeRateAsync(HttpClient admin, int rate)
    {
        var bytes = await admin.GetByteArrayAsync("/api/electronic-rentals/terms/import/template");
        var current = await RentalTemplatePublicationTests.Preview(admin, bytes);
        var file = RentalTemplateDocx.Write(current.Content with { RateBps = rate });
        var preview = await RentalTemplatePublicationTests.Preview(admin, file);
        using var saved = await RentalTemplatePublicationTests.Publish(admin, file, preview, "Kiểm thử thay đổi tỷ lệ");
        saved.EnsureSuccessStatusCode();
        return (await RentalTemplatePublicationTests.Preview(admin, file)).CurrentDepositPolicyVersionId;
    }
}
