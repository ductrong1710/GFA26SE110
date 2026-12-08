using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Interfaces;
using FluentValidation;

namespace FarmMonitoring.Application.Features.TechnicalSupport;

public sealed record MaterialQuantity(int ProductId, int Quantity);
public sealed record ServiceMaterialProduct(int ProductId, string? Sku, string Title);
public abstract record ServiceMaterialProposal(string Reason, MaterialQuantity[] Lines);
public sealed record CreateServiceMaterialRequest(string RequestId, string Reason, MaterialQuantity[] Lines) : ServiceMaterialProposal(Reason, Lines);
public sealed record ReviseServiceMaterialRequest(int ExpectedVersion, string Reason, MaterialQuantity[] Lines) : ServiceMaterialProposal(Reason, Lines);
public sealed record ReviewMaterialQuantity(int ExpectedVersion, bool? Approve, string? Reason);
public sealed record CancelServiceMaterial(int ExpectedRevision, string Reason);
public sealed record MaterialDispositionResponse(string Kind, int ActorId, DateTimeOffset RecordedAt, string Reason);
public sealed record ServiceMaterialSummary(int Id, int JobId, string RequestId, int Revision, string Status);
public sealed record MaterialSerialInput(int ProductId, string Serial);
public sealed record SelectMaterialSerials(int ExpectedVersion, MaterialSerialInput[] Serials);
public sealed record MaterialSerialResponse(int Id, int InventoryDeviceId, string Serial, int SelectedById,
    DateTimeOffset SelectedAt, DateTimeOffset? ReleasedAt, int? IssueMovementId);
public sealed record ServiceMaterialLineResponse(int ProductId, string? Sku, string Title, int Quantity,
    IReadOnlyList<MaterialSerialResponse> Serials);
public sealed record MaterialQuantityDecision(bool Approved, string Reason, int ReviewedById, DateTimeOffset ReviewedAt);
public sealed record ServiceMaterialVersionResponse(int Version, int SubmittedById, DateTimeOffset SubmittedAt,
    string Reason, IReadOnlyList<ServiceMaterialLineResponse> Lines, MaterialQuantityDecision? QuantityReview,
    MaterialQuantityDecision? IssueReview);
public sealed record ServiceMaterialDetail(int Id, int JobId, string RequestId, int Revision, string Status,
    IReadOnlyList<ServiceMaterialVersionResponse> Versions, MaterialDispositionResponse? Disposition);

public sealed class CancelServiceMaterialValidator : AbstractValidator<CancelServiceMaterial>
{
    public CancelServiceMaterialValidator()
    {
        RuleFor(x => x.ExpectedRevision).GreaterThan(0).WithMessage("Chọn phiên bản hiện tại của phiếu vật tư.");
        RuleFor(x => x.Reason).NotEmpty().WithMessage("Nhập lý do hủy phiếu vật tư.")
            .MaximumLength(2000).WithMessage("Lý do dài tối đa 2.000 ký tự.");
    }
}

public abstract class ServiceMaterialProposalValidator<T> : AbstractValidator<T> where T : ServiceMaterialProposal
{
    protected ServiceMaterialProposalValidator()
    {
        RuleFor(x => x.Reason).NotEmpty().WithMessage("Nhập lý do yêu cầu vật tư.")
            .MaximumLength(2000).WithMessage("Lý do dài tối đa 2.000 ký tự.");
        RuleFor(x => x.Lines).Cascade(CascadeMode.Stop).NotEmpty().WithMessage("Chọn ít nhất một SKU.")
            .Must(lines => lines.DistinctBy(line => line?.ProductId).Count() == lines.Length)
            .WithMessage("Mỗi SKU chỉ được xuất hiện một lần.");
        RuleForEach(x => x.Lines).NotNull().WithMessage("Nhập SKU và số lượng.").ChildRules(line =>
        {
            line.RuleFor(x => x.ProductId).GreaterThan(0).WithMessage("Chọn SKU hợp lệ.");
            line.RuleFor(x => x.Quantity).GreaterThan(0).WithMessage("Số lượng phải lớn hơn 0.");
        });
    }
}

public sealed class ServiceMaterialValidator : ServiceMaterialProposalValidator<CreateServiceMaterialRequest>
{
    public ServiceMaterialValidator() => RuleFor(x => x.RequestId).NotEmpty().WithMessage("Nhập khóa gửi phiếu.")
        .MaximumLength(100).WithMessage("Khóa gửi phiếu dài tối đa 100 ký tự.");
}

public sealed class RevisedMaterialValidator : ServiceMaterialProposalValidator<ReviseServiceMaterialRequest>
{
    public RevisedMaterialValidator() => RuleFor(x => x.ExpectedVersion).GreaterThan(0).WithMessage("Chọn phiên bản đề nghị hợp lệ.");
}

public sealed class MaterialQuantityReviewValidator : AbstractValidator<ReviewMaterialQuantity>
{
    public MaterialQuantityReviewValidator()
    {
        RuleFor(x => x.ExpectedVersion).GreaterThan(0).WithMessage("Chọn phiên bản đề nghị hợp lệ.");
        RuleFor(x => x.Approve).NotNull().WithMessage("Chọn duyệt hoặc trả đề nghị.");
        RuleFor(x => x.Reason).MaximumLength(2000).WithMessage("Lý do dài tối đa 2.000 ký tự.");
        RuleFor(x => x.Reason).NotEmpty().When(x => x.Approve == false).WithMessage("Nhập lý do trả đề nghị vật tư.");
    }
}

public sealed class MaterialSerialValidator : AbstractValidator<SelectMaterialSerials>
{
    public MaterialSerialValidator()
    {
        RuleFor(x => x.ExpectedVersion).GreaterThan(0).WithMessage("Chọn phiên bản khai serial hợp lệ.");
        RuleFor(x => x.Serials).Cascade(CascadeMode.Stop).NotEmpty().WithMessage("Nhập danh sách serial.")
            .Must(items => items.DistinctBy(i => i?.Serial?.Trim(), StringComparer.Ordinal).Count() == items.Length)
            .WithMessage("Mỗi serial chỉ được khai một lần.");
        RuleForEach(x => x.Serials).NotNull().WithMessage("Nhập SKU và serial.").ChildRules(item =>
        {
            item.RuleFor(x => x.ProductId).GreaterThan(0).WithMessage("Chọn SKU hợp lệ.");
            item.RuleFor(x => x.Serial).Must(code => !string.IsNullOrWhiteSpace(code) &&
                code.Trim().Length <= 120 && !code.Any(char.IsControl)).WithMessage("Nhập serial hợp lệ, tối đa 120 ký tự.");
        });
    }
}

public sealed class ServiceMaterialService(IServiceMaterialRepository repository, ICurrentUser current,
    IValidator<CreateServiceMaterialRequest> requests, IValidator<PageQuery> pages,
    IValidator<ReviseServiceMaterialRequest> revisions, IValidator<ReviewMaterialQuantity> reviews,
    IValidator<SelectMaterialSerials> serials, IValidator<CancelServiceMaterial> cancellations)
{
    private int Actor => current.UserId ?? throw new AuthException("Vui lòng đăng nhập.");

    public async Task<ServiceMaterialDetail> CancelAsync(int jobId, int id, CancelServiceMaterial request, CancellationToken ct)
    {
        await cancellations.ValidateAndThrowAsync(request, ct);
        return await repository.CancelAsync(jobId, id, Actor, request with { Reason = request.Reason.Trim() }, ct);
    }

    public async Task<(ServiceMaterialDetail Detail, bool Created)> SubmitAsync(int jobId, CreateServiceMaterialRequest request, CancellationToken ct)
    {
        await requests.ValidateAndThrowAsync(request, ct);
        return await repository.SubmitAsync(jobId, Actor, request with
        {
            RequestId = request.RequestId.Trim(), Reason = request.Reason.Trim(),
            Lines = request.Lines.OrderBy(line => line.ProductId).ToArray()
        }, ct);
    }

    public async Task<PagedResult<ServiceMaterialSummary>> ListAsync(int jobId, PageQuery query, CancellationToken ct)
    {
        await pages.ValidateAndThrowAsync(query, ct);
        return await repository.ListAsync(jobId, Actor, query, ct);
    }

    public Task<ServiceMaterialDetail> GetAsync(int jobId, int id, CancellationToken ct) =>
        repository.GetAsync(jobId, id, Actor, ct);

    public Task<IReadOnlyList<ServiceMaterialProduct>> ProductsAsync(int jobId, CancellationToken ct) =>
        repository.ProductsAsync(jobId, Actor, ct);

    public async Task<ServiceMaterialDetail> ReviseAsync(int jobId, int id, ReviseServiceMaterialRequest request, CancellationToken ct)
    {
        await revisions.ValidateAndThrowAsync(request, ct);
        return await repository.ReviseAsync(jobId, id, Actor, request, ct);
    }

    public async Task<ServiceMaterialDetail> SelectSerialsAsync(int jobId, int id, SelectMaterialSerials request, CancellationToken ct)
    {
        await serials.ValidateAndThrowAsync(request, ct);
        return await repository.SelectSerialsAsync(jobId, id, Actor, request with
        {
            Serials = request.Serials.Select(s => s with { Serial = s.Serial.Trim() }).ToArray()
        }, ct);
    }

    public async Task<ServiceMaterialDetail> ReviewIssueAsync(int jobId, int id, ReviewMaterialQuantity request, CancellationToken ct)
    {
        await reviews.ValidateAndThrowAsync(request, ct);
        return await repository.ReviewIssueAsync(jobId, id, Actor, request, ct);
    }

    public async Task<ServiceMaterialDetail> ReviewAsync(int jobId, int id, ReviewMaterialQuantity review, CancellationToken ct)
    {
        await reviews.ValidateAndThrowAsync(review, ct);
        return await repository.ReviewAsync(jobId, id, Actor, review, ct);
    }
}
