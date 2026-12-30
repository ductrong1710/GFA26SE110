using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Rentals;
using FarmMonitoring.Domain.Entities;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

public sealed partial class ElectronicRentalRepository
{
    // One SQL statement, including on databases that have not yet applied the version links.
    // The manual settings still publish terms and the current deposit policy independently.
    private async Task<RentalTemplateData> CurrentTemplateAsync(CancellationToken ct) =>
        await (from t in db.Set<RentalTermsVersion>().AsNoTracking().OrderByDescending(t => t.Id).Take(1)
               from p in db.Set<RentalDepositPolicyVersion>().AsNoTracking().OrderByDescending(p => p.Id).Take(1)
               select new RentalTemplateData(t.Company, t.Address, t.TaxId, t.Representative, t.Contact,
                   t.Terms, p.RateBps, t.NonPaymentForfeiture)).SingleOrDefaultAsync(ct)
        ?? throw new ConflictException("Chưa có đủ điều khoản và chính sách đặt cọc hiện hành.");

    public async Task<byte[]> ExportTemplateAsync(int user, CancellationToken ct)
    {
        if (!(await ActorAsync(user, ct)).Admin) throw AccessDeniedException.OutsideScope();
        var current = await CurrentTemplateAsync(ct);
        current = current with { Terms = RentalTemplateDocx.BusinessTerms(current.Terms) };
        ValidateTemplate(current, current.NonPaymentForfeiture);
        return RentalTemplateDocx.Write(current);
    }

    public async Task<RentalTemplateData> ReadTemplateAsync(int user, string fileName, Stream source, CancellationToken ct)
    {
        if (!(await ActorAsync(user, ct)).Admin) throw AccessDeniedException.OutsideScope();
        var current = await CurrentTemplateAsync(ct);
        var data = await RentalTemplateDocx.ReadAsync(fileName, source, ct);
        ValidateTemplate(data, current.NonPaymentForfeiture);
        return data with { HasChanges = !data.SameContentAs(current) };
    }

    private void ValidateTemplate(RentalTemplateData data, bool preserveForfeiture)
    {
        ValidateTerms(new TermsInput(data.Company, data.Address, data.TaxId, data.Representative, data.Contact, data.Terms));
        if (preserveForfeiture && !RentalTermsContent.HasForfeiture(data.Terms))
            throw new ValidationException([new ValidationFailure("terms",
                "Không còn nhận diện được quy định giữ tiền cọc khi hủy hợp đồng. Hãy kiểm tra nội dung, các ngoại lệ và khoản bị trùng so với mẫu hiện hành.")]);
    }
}
