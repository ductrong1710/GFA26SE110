using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Xml.Linq;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Rentals;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure;
using FarmMonitoring.Infrastructure.Persistence;
using FarmMonitoring.Infrastructure.Persistence.Repositories;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

[Collection("PostgreSQL Auth")]
public sealed class RentalTemplateDocxTests
{
    private static async Task<int> SaveAsync(ElectronicRentalRepository repo, int actor,
        ElectronicRentalRepository.TermsInput input, int rate = 3000)
    {
        var bytes = RentalTemplateDocx.Write(new(input.Company, input.Address, input.TaxId!, input.Representative,
            input.Contact, input.Terms, rate, false));
        var preview = await repo.ReadTemplateAsync(actor, "test.docx", new MemoryStream(bytes), default);
        return (await repo.PublishTemplateAsync(actor, "test.docx", new MemoryStream(bytes), preview.SourceSha256,
            preview.CurrentTermsVersionId, preview.CurrentDepositPolicyVersionId, null, default)).TermsVersionId;
    }

    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    [Fact]
    public async Task Round_trip_and_edits_use_current_settings_in_a_read_only_transaction()
    {
        await using var factory = new ApiFactory { SeedAccountDomain = "example.test" };
        await factory.InitializeAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var repo = scope.ServiceProvider.GetRequiredService<ElectronicRentalRepository>();
        var admin = await db.Users.Where(u => u.Email == factory.SeedAdminEmail).Select(u => u.Id).SingleAsync();
        var owner = await db.Users.Where(u => u.Email == factory.SeedOwnerEmail).Select(u => u.Id).SingleAsync();
        var terms = (await repo.TermsTemplateAsync(admin, default)).Trim().ReplaceLineEndings("\n");
        var versionLine = terms.Split('\n').Single(line => line.StartsWith("Phiên bản điều khoản ", StringComparison.Ordinal));
        var expected = terms.Replace(versionLine + "\n\n", "", StringComparison.Ordinal);
        var input = new ElectronicRentalRepository.TermsInput("Fixture", "Địa chỉ thử nghiệm", "1234567890",
            "Người đại diện", "admin@example.test", terms);
        for (var i = 1; i <= 3; i++)
            await SaveAsync(repo, admin, input with { Company = $"Fixture {i}" });
        db.ChangeTracker.Clear();
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY");
        var bytes = await repo.ExportTemplateAsync(admin, default);
        using (var package = WordprocessingDocument.Open(new MemoryStream(bytes), false))
        {
            Assert.Empty(new OpenXmlValidator().Validate(package));
            Assert.DoesNotContain("Phiên bản điều khoản", package.MainDocumentPart!.Document.InnerText);
        }
        Task<ElectronicRentalRepository.TemplatePreview> Read(byte[] file, string name = "template.docx") =>
            repo.ReadTemplateAsync(admin, name, new MemoryStream(file), default);
        var preview = await Read(bytes);
        var current = preview.Content;
        Assert.Equal(new RentalTemplateData("Fixture 3", input.Address, input.TaxId!, input.Representative,
            input.Contact, expected, 3000, true), current);
        Assert.False(preview.HasChanges);
        foreach (var label in new[] { versionLine, "Phiên bản điều khoản V12.7.2", "Phiên bản điều khoản: 42" })
        {
            var legacy = Edit(bytes, x => Text(x, "sf_terms").Parent!.Parent!.AddAfterSelf(
                new XElement(W + "p", new XElement(W + "r", new XElement(W + "t", label))),
                new XElement(W + "p")));
            var old = await Read(legacy);
            Assert.Equal(current, old.Content);
            Assert.False(old.HasChanges);
        }
        var quoted = expected + "\nPhiên bản điều khoản V12.7";
        Assert.Equal(quoted, RentalTemplateDocx.BusinessTerms(quoted));
        Assert.True((await Read(RentalTemplateDocx.Write(current with { Terms = quoted }))).HasChanges);
        Assert.Equal(19, RentalTermsContent.ReadForPublication(current.Terms)!.Articles.Count);
        foreach (var number in new[] { "4.2.", "4.4.", "15.3.", "16.6." })
            Assert.Contains(terms.Split('\n').Single(l => l.StartsWith(number, StringComparison.Ordinal)), current.Terms);

        var changed = Edit(bytes, xml =>
        {
            Text(xml, "sf_company").Value = "Công ty thử nghiệm";
            Text(xml, "sf_deposit_rate").Value = "40%";
            var first = Text(xml, "sf_terms");
            var rest = first.Value[3..];
            first.Value = first.Value[..3];
            first.Parent!.AddAfterSelf(new XElement(W + "r", new XElement(W + "t", rest)));
        });
        Assert.Equal(current with { Company = "Công ty thử nghiệm", RateBps = 4000 }, (await Read(changed)).Content);

        var last = expected.LastIndexOf("Điều 19.", StringComparison.Ordinal);
        foreach (var edited in new[] { expected[..last].TrimEnd(), expected + "\n\nĐiều 20. Kiểm tra\nVăn bản 5%\nDòng thứ hai." })
        {
            var result = await Read(RentalTemplateDocx.Write(current with { Terms = edited }));
            Assert.True(result.HasChanges);
            Assert.Equal(current with { Terms = edited }, result.Content);
        }
        var removed = terms.Replace("tiền cọc đã thanh toán không được hoàn lại", "tiền cọc đã thanh toán được hoàn lại");
        var error = await Assert.ThrowsAsync<ValidationException>(() => Read(RentalTemplateDocx.Write(current with { Terms = removed })));
        Assert.Contains("giữ tiền cọc", error.Message);
        await Assert.ThrowsAsync<ValidationException>(() => Read(Edit(bytes, x => Text(x, "sf_address").Value = "")));
        await Assert.ThrowsAsync<ValidationException>(() => Read(Edit(bytes, x => Text(x, "sf_company").Value = new string('a', 301))));
        await Assert.ThrowsAsync<ValidationException>(() => Read(RentalTemplateDocx.Write(current with { Terms = terms.Replace("Điều 1.", "Điều 9.") })));
        await Assert.ThrowsAsync<ValidationException>(() => Read(bytes, "template.docm"));
        await Assert.ThrowsAsync<AccessDeniedException>(() => repo.ExportTemplateAsync(owner, default));
        await Assert.ThrowsAsync<AccessDeniedException>(() => repo.ReadTemplateAsync(owner, "file.docx", new MemoryStream(bytes), default));
        Assert.Empty(db.ChangeTracker.Entries());
        Assert.Equal(3, await db.Set<RentalTermsVersion>().CountAsync());
        Assert.Equal(1, await db.Set<RentalDepositPolicyVersion>().CountAsync());
        await tx.RollbackAsync();
    }

    [Fact]
    public async Task Admin_download_and_preview_compare_the_same_file_against_both_current_versions()
    {
        const string path = "/api/electronic-rentals/terms/import/";
        await using var factory = new ApiFactory { SeedAccountDomain = "example.test" };
        await factory.InitializeAsync();
        using var guest = factory.CreateApiClient();
        using var owner = await Login(factory.SeedOwnerEmail);
        using var admin = await Login(factory.SeedAdminEmail);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var repo = scope.ServiceProvider.GetRequiredService<ElectronicRentalRepository>();
        var id = await db.Users.Where(u => u.Email == factory.SeedAdminEmail).Select(u => u.Id).SingleAsync();
        var input = new ElectronicRentalRepository.TermsInput("Fixture", "Địa chỉ", "1234567890",
            "Đại diện", "admin@example.test", await repo.TermsTemplateAsync(id, default));
        var version = await SaveAsync(repo, id, input);
        var before = await Snapshot();

        using var download = await admin.GetAsync(path + "template");
        download.EnsureSuccessStatusCode();
        Assert.Equal("Mau_hop_dong_SmartFarm.docx", download.Content.Headers.ContentDisposition!.FileNameStar);
        Assert.Equal("application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            download.Content.Headers.ContentType!.MediaType);
        var bytes = await download.Content.ReadAsByteArrayAsync();
        foreach (var (client, status) in new[] { (guest, HttpStatusCode.Unauthorized), (owner, HttpStatusCode.Forbidden) })
        {
            using var get = await client.GetAsync(path + "template");
            Assert.Equal(status, get.StatusCode);
            using var post = await Upload(client, bytes);
            Assert.Equal(status, post.StatusCode);
        }

        var original = await Preview(bytes);
        Assert.Equal(version, original.GetProperty("currentTermsVersionId").GetInt32());
        Assert.Equal(1, original.GetProperty("currentDepositPolicyVersionId").GetInt32());
        Assert.Equal(19, original.GetProperty("articleCount").GetInt32());
        var content = original.GetProperty("content").Deserialize<RentalTemplateData>(JsonSerializerOptions.Web)!;
        Assert.Equal(await Parse(bytes), content);
        Assert.True(content.NonPaymentForfeiture);
        Assert.Equal(3000, content.RateBps);
        var legacy = Edit(bytes, x => Text(x, "sf_terms").Parent!.Parent!.AddAfterSelf(
            new XElement(W + "p", new XElement(W + "r", new XElement(W + "t", "Phiên bản điều khoản V99.2")))));
        await Preview(legacy);
        var rate = await Preview(Edit(bytes, x => Text(x, "sf_deposit_rate").Value = "40%"), "rateBps");
        Assert.Equal(4000, rate.GetProperty("content").GetProperty("rateBps").GetInt32());
        var edited = content with { Company = "Mới", Address = "Địa chỉ mới", TaxId = "9876543210",
            Representative = "Đại diện mới", Contact = "new@example.test", Terms = content.Terms + "\n\nĐiều 20. Mới\nNội dung." };
        var result = await Preview(RentalTemplateDocx.Write(edited),
            "company", "address", "taxId", "representative", "contact", "terms");
        Assert.Equal(20, result.GetProperty("articleCount").GetInt32());
        Assert.Equal(edited, result.GetProperty("content").Deserialize<RentalTemplateData>(JsonSerializerOptions.Web));

        await Reject(bytes, ".docx", "wrong.pdf");
        await Reject(bytes[..80], "Không đọc được");
        await Reject(new byte[RentalTemplateDocx.MaxBytes + 1], "2 MB");
        await Reject(Edit(bytes, x => Control(x, "sf_tax_id").Remove()), "sf_tax_id");
        await Reject(Edit(bytes, x => Text(x, "sf_company").Value = ""), "doanh nghiệp");
        await Reject(Edit(bytes, x => Text(x, "sf_deposit_rate").Value = "0%"), "tỷ lệ");
        await Reject(RentalTemplateDocx.Write(content with { Terms = content.Terms.Replace(
            "tiền cọc đã thanh toán không được hoàn lại", "tiền cọc đã thanh toán được hoàn lại") }), "giữ tiền cọc");
        Assert.Equal(before, await Snapshot());

        // Simulate independent manual updates between previews, without changing the source file.
        await RentalTemplateFixture.ChangeRateAsync(admin, 4000);
        var policy = await Preview(bytes, "rateBps");
        Assert.Equal(2, policy.GetProperty("currentDepositPolicyVersionId").GetInt32());
        Assert.Equal(version + 1, policy.GetProperty("currentTermsVersionId").GetInt32());
        var next = await SaveAsync(repo, id, input with { Company = "Fixture mới" }, 4000);
        var latest = await Preview(bytes, "company", "rateBps");
        Assert.Equal(next, latest.GetProperty("currentTermsVersionId").GetInt32());
        Assert.Equal(2, latest.GetProperty("currentDepositPolicyVersionId").GetInt32());

        async Task<string> Snapshot() => JsonSerializer.Serialize(new
        {
            Terms = await db.Set<RentalTermsVersion>().AsNoTracking().ToListAsync(),
            Policies = await db.Set<RentalDepositPolicyVersion>().AsNoTracking().ToListAsync()
        });

        async Task<HttpClient> Login(string email)
        {
            var client = factory.CreateApiClient();
            using var response = await client.PostAsJsonAsync("/api/auth/login", new { email, password = "Test-password-123!" });
            response.EnsureSuccessStatusCode();
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            client.DefaultRequestHeaders.Authorization = new("Bearer", body.GetProperty("data").GetProperty("accessToken").GetString());
            return client;
        }

        static async Task<HttpResponseMessage> Upload(HttpClient client, byte[] file, string name = "file.docx")
        {
            using var form = new MultipartFormDataContent();
            form.Add(new ByteArrayContent(file), "file", name);
            return await client.PostAsync(path + "preview", form);
        }

        async Task<JsonElement> Preview(byte[] file, params string[] fields)
        {
            using var response = await Upload(admin, file);
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            var data = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
            Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(file)), data.GetProperty("sourceSha256").GetString());
            Assert.Equal(fields.Length != 0, data.GetProperty("hasChanges").GetBoolean());
            Assert.Equal(fields, data.GetProperty("changedFields").Deserialize<string[]>());
            return data;
        }

        async Task Reject(byte[] file, string message, string name = "file.docx")
        {
            using var response = await Upload(admin, file, name);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            var error = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Contains(message, error.GetProperty("message").GetString(), StringComparison.OrdinalIgnoreCase);
        }
    }

    private static byte[] Template() => RentalTemplateDocx.Write(new("Fixture", "Address", "1234567890",
        "Representative", "admin@example.test", "Điều 1. Phạm vi\nNội dung 8%", 3000, false));

    [Theory]
    [InlineData("0,01%", 1)]
    [InlineData("30.55%", 3055)]
    [InlineData("100 %", 10000)]
    [InlineData("0%", null)]
    [InlineData("100,01%", null)]
    [InlineData("-30%", null)]
    [InlineData("30", null)]
    [InlineData("30,123%", null)]
    [InlineData("30% hoặc 40%", null)]
    [InlineData("", null)]
    public async Task Reads_only_the_dedicated_rate_control(string rate, int? expected)
    {
        var edited = Edit(Template(), x => Text(x, "sf_deposit_rate").Value = rate);
        if (expected.HasValue) Assert.Equal(expected.Value, (await Parse(edited)).RateBps);
        else await Assert.ThrowsAsync<ValidationException>(() => Parse(edited));
    }

    [Fact]
    public async Task Rejects_missing_duplicate_or_unrepresentable_content_and_invalid_packages()
    {
        var bytes = Template();
        var missing = Edit(bytes, x => Control(x, "sf_company").Remove());
        var duplicate = Edit(bytes, x => Control(x, "sf_contact").AddAfterSelf(new XElement(Control(x, "sf_contact"))));
        Assert.Contains("sf_company", (await Assert.ThrowsAsync<ValidationException>(() => Parse(missing))).Message);
        Assert.Contains("sf_contact", (await Assert.ThrowsAsync<ValidationException>(() => Parse(duplicate))).Message);
        foreach (var element in new[] { "ins", "del", "drawing", "fldChar", "altChunk", "numPr" })
            await Assert.ThrowsAsync<ValidationException>(() => Parse(Edit(bytes, x =>
                Text(x, "sf_terms").AddBeforeSelf(new XElement(W + element)))));
        var outside = Edit(bytes, x => Control(x, "sf_terms").AddAfterSelf(
            new XElement(W + "p", new XElement(W + "r", new XElement(W + "t", "Nội dung ngoài mẫu")))));
        await Assert.ThrowsAsync<ValidationException>(() => Parse(outside));
        var malformed = Edit(bytes, x => Control(x, "sf_terms").Add(new XElement(W + "t", "Đoạn đặt sai vị trí")));
        await Assert.ThrowsAsync<ValidationException>(() => Parse(malformed));
        await Assert.ThrowsAsync<ValidationException>(() => Parse(bytes[..100]));
        await Assert.ThrowsAsync<ValidationException>(() => Parse(new byte[RentalTemplateDocx.MaxBytes + 1]));
        await Assert.ThrowsAsync<ValidationException>(() => Parse([]));
    }

    private static async Task<RentalTemplateData> Parse(byte[] bytes) =>
        (await RentalTemplateDocx.ReadAsync("template.docx", new MemoryStream(bytes), default)).Content;

    private static XElement Control(XDocument xml, string tag) =>
        xml.Descendants(W + "tag").Single(t => (string?)t.Attribute(W + "val") == tag).Parent!.Parent!;

    private static XElement Text(XDocument xml, string tag) => Control(xml, tag).Descendants(W + "t").First();

    private static byte[] Edit(byte[] original, Action<XDocument> change)
    {
        using var buffer = new MemoryStream();
        buffer.Write(original);
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Update, true))
        {
            var entry = zip.GetEntry("word/document.xml")!;
            XDocument xml;
            using (var input = entry.Open()) xml = XDocument.Load(input, LoadOptions.PreserveWhitespace);
            change(xml);
            entry.Delete();
            using var output = zip.CreateEntry("word/document.xml").Open();
            xml.Save(output, SaveOptions.DisableFormatting);
        }
        return buffer.ToArray();
    }
}
