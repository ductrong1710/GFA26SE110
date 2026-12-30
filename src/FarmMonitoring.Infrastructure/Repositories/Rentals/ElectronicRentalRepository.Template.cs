using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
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

    public sealed record TemplatePublication(bool Published, int TermsVersionId, int DepositPolicyVersionId);

    public async Task<TemplatePublication> PublishTemplateAsync(int user, string fileName, Stream source,
        string? sourceSha256, int expectedTermsVersionId, int expectedDepositPolicyVersionId,
        string? changeReason, CancellationToken ct)
    {
        if (!(await ActorAsync(user, ct)).Admin) throw AccessDeniedException.OutsideScope();
        if (expectedTermsVersionId <= 0 || expectedDepositPolicyVersionId <= 0 ||
            sourceSha256 is not { Length: 64 } || !sourceSha256.All(char.IsAsciiHexDigit))
            throw new ValidationException("Thiếu hoặc sai thông tin xác nhận. Hãy xem trước lại mẫu Word.");

        var (data, hash) = await RentalTemplateDocx.ReadAsync(fileName, source, ct);
        if (!hash.Equals(sourceSha256, StringComparison.OrdinalIgnoreCase))
            throw new ConflictException("Tệp Word đã thay đổi. Hãy xem trước lại trước khi phát hành.");

        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, ct);
        // All writers needing both locks take the policy advisory lock before the terms table lock.
        await RentalDepositPolicyRepository.LockForUpdateAsync(db, ct);
        await LockTermsAsync(ct);
        var current = await CurrentTemplateAsync(ct);
        if (current.TermsId != expectedTermsVersionId || current.PolicyId != expectedDepositPolicyVersionId)
            throw new ConflictException("Điều khoản hoặc chính sách cọc đã thay đổi. Hãy xem trước lại mẫu Word.");

        ValidateTemplate(data, current.Content.NonPaymentForfeiture);
        if (data.ChangesFrom(current.Content).Length == 0)
        {
            await tx.CommitAsync(ct);
            return new(false, current.TermsId, current.PolicyId);
        }

        var policyId = current.PolicyId;
        var now = clock.GetUtcNow();
        if (data.RateBps != current.Content.RateBps)
        {
            var request = new UpdateRentalDepositPolicy(current.PolicyId, data.RateBps, changeReason);
            var reason = RentalDepositPolicyRepository.ValidateChange(request);
            var policy = RentalDepositPolicyRepository.NextVersion(request, reason, user, now);
            db.Add(policy);
            await db.SaveChangesAsync(ct);
            policyId = policy.Id;
        }

        var termsId = await InsertTermsAsync(user, ToTermsInput(data), ct, policyId, now);
        await tx.CommitAsync(ct);
        return new(true, termsId, policyId);
    }

    private static TermsInput ToTermsInput(RentalTemplateData data) =>
        new(data.Company, data.Address, data.TaxId, data.Representative, data.Contact, data.Terms);

    private void ValidateTemplate(RentalTemplateData data, bool preserveForfeiture)
    {
        ValidateTerms(ToTermsInput(data));
        if (preserveForfeiture && !RentalTermsContent.HasForfeiture(data.Terms))
            throw new ValidationException([new ValidationFailure("terms",
                "Không còn nhận diện được quy định giữ tiền cọc khi hủy hợp đồng. Hãy kiểm tra nội dung, các ngoại lệ và khoản bị trùng so với mẫu hiện hành.")]);
    }
}
