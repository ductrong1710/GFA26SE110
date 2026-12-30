using System.IO.Compression;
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
            await repo.SaveTermsAsync(admin, input with { Company = $"Fixture {i}" }, default);
        db.ChangeTracker.Clear();
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY");
        var bytes = await repo.ExportTemplateAsync(admin, default);
        using (var package = WordprocessingDocument.Open(new MemoryStream(bytes), false))
        {
            Assert.Empty(new OpenXmlValidator().Validate(package));
            Assert.DoesNotContain("Phiên bản điều khoản", package.MainDocumentPart!.Document.InnerText);
        }
        Task<RentalTemplateData> Read(byte[] file, string name = "template.docx") =>
            repo.ReadTemplateAsync(admin, name, new MemoryStream(file), default);
        var current = await Read(bytes);
        Assert.Equal(new RentalTemplateData("Fixture 3", input.Address, input.TaxId!, input.Representative,
            input.Contact, expected, 3000, true), current);
        Assert.False(current.HasChanges);
        foreach (var label in new[] { versionLine, "Phiên bản điều khoản V12.7.2", "Phiên bản điều khoản: 42" })
        {
            var legacy = Edit(bytes, x => Text(x, "sf_terms").Parent!.Parent!.AddAfterSelf(
                new XElement(W + "p", new XElement(W + "r", new XElement(W + "t", label))),
                new XElement(W + "p")));
            Assert.Equal(current, await Read(legacy));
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
        Assert.Equal(current with { Company = "Công ty thử nghiệm", RateBps = 4000, HasChanges = true }, await Read(changed));

        var last = expected.LastIndexOf("Điều 19.", StringComparison.Ordinal);
        foreach (var edited in new[] { expected[..last].TrimEnd(), expected + "\n\nĐiều 20. Kiểm tra\nVăn bản 5%\nDòng thứ hai." })
        {
            var result = await Read(RentalTemplateDocx.Write(current with { Terms = edited }));
            Assert.Equal(current with { Terms = edited, HasChanges = true }, result);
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

    private static Task<RentalTemplateData> Parse(byte[] bytes) =>
        RentalTemplateDocx.ReadAsync("template.docx", new MemoryStream(bytes), default);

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
