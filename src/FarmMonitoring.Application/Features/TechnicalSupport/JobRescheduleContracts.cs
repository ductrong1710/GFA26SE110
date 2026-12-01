using FarmMonitoring.Application.Common;
using FluentValidation;
namespace FarmMonitoring.Application.Features.TechnicalSupport;
public sealed record JobRescheduleRequestDto(int ExpectedRevision, string Reason, DateTimeOffset EarliestAt, EvidenceImageData[] Evidence);
public sealed class JobRescheduleRequestValidator : AbstractValidator<JobRescheduleRequestDto>
{
    public JobRescheduleRequestValidator()
    {
        RuleFor(x => x.ExpectedRevision).InclusiveBetween(1, int.MaxValue - 1);
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(2000);
        RuleFor(x => x.Evidence).NotEmpty();
    }
}
public sealed record JobRescheduleReview(int ExpectedRevision, bool Approve, string Note, DateTimeOffset? ScheduledAt = null,
    DateTimeOffset? ScheduledEndAt = null, DateTimeOffset? DepartureAt = null, DateTimeOffset? ReturnAt = null);
public sealed class JobRescheduleReviewValidator : AbstractValidator<JobRescheduleReview>
{
    public JobRescheduleReviewValidator()
    {
        // Approval increments the job for assignment and for the review history.
        RuleFor(x => x.ExpectedRevision).InclusiveBetween(1, int.MaxValue - 2);
        RuleFor(x => x.Note).NotEmpty().MaximumLength(2000);
        RuleFor(x => x.ScheduledAt).NotNull().When(x => x.Approve);
    }
}
