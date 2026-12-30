using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Rentals;
using FarmMonitoring.Domain.Entities;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class ElectronicRentalRepository
{
    public const int MaxTemplateBytes = RentalTemplateDocx.MaxBytes;

    public sealed record TemplatePreview(RentalTemplateData Content, int ArticleCount, string[] ChangedFields,
        string SourceSha256, int CurrentTermsVersionId, int CurrentDepositPolicyVersionId)
    {
        public bool HasChanges => ChangedFields.Length != 0;
    }

    private sealed record CurrentTemplate(int TermsId, int PolicyId, RentalTemplateData Content);

    // One SQL statement, including on databases that have not yet applied the version links.
    // The manual settings still publish terms and the current deposit policy independently.
    private async Task<CurrentTemplate> CurrentTemplateAsync(CancellationToken ct) =>
        await (from t in db.Set<RentalTermsVersion>().AsNoTracking().OrderByDescending(t => t.Id).Take(1)
               from p in db.Set<RentalDepositPolicyVersion>().AsNoTracking().OrderByDescending(p => p.Id).Take(1)
               select new CurrentTemplate(t.Id, p.Id, new RentalTemplateData(t.Company, t.Address, t.TaxId, t.Representative, t.Contact,
                   t.Terms, p.RateBps, t.NonPaymentForfeiture))).SingleOrDefaultAsync(ct)
        ?? throw new ConflictException("Chưa có đủ điều khoản và chính sách đặt cọc hiện hành.");

    public async Task<byte[]> ExportTemplateAsync(int user, CancellationToken ct)
    {
        if (!(await ActorAsync(user, ct)).Admin) throw AccessDeniedException.OutsideScope();
        var current = (await CurrentTemplateAsync(ct)).Content;
        current = current with { Terms = RentalTemplateDocx.BusinessTerms(current.Terms) };
        ValidateTemplate(current, current.NonPaymentForfeiture);
        return RentalTemplateDocx.Write(current);
    }

    public async Task<TemplatePreview> ReadTemplateAsync(int user, string fileName, Stream source, CancellationToken ct)
    {
        if (!(await ActorAsync(user, ct)).Admin) throw AccessDeniedException.OutsideScope();
        var (data, hash) = await RentalTemplateDocx.ReadAsync(fileName, source, ct);
        var current = await CurrentTemplateAsync(ct);
        ValidateTemplate(data, current.Content.NonPaymentForfeiture);
        return new(data, RentalTermsContent.ReadForPublication(data.Terms)!.Articles.Count,
            data.ChangesFrom(current.Content), hash, current.TermsId, current.PolicyId);
    }

    private void ValidateTemplate(RentalTemplateData data, bool preserveForfeiture)
    {
        ValidateTerms(new TermsInput(data.Company, data.Address, data.TaxId, data.Representative, data.Contact, data.Terms));
        if (preserveForfeiture && !RentalTermsContent.HasForfeiture(data.Terms))
            throw new ValidationException([new ValidationFailure("terms",
                "Không còn nhận diện được quy định giữ tiền cọc khi hủy hợp đồng. Hãy kiểm tra nội dung, các ngoại lệ và khoản bị trùng so với mẫu hiện hành.")]);
    }
}
