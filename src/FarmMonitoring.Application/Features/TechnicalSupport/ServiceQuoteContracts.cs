using FluentValidation;

namespace FarmMonitoring.Application.Features.TechnicalSupport;

// planId in the URL identifies one immutable quote version; ExpectedRevision is the job revision.
public sealed class OwnerPlanDecisionValidator : AbstractValidator<OwnerPlanDecision>
{
    public OwnerPlanDecisionValidator()
    {
        RuleFor(x => x.ExpectedRevision).InclusiveBetween(1, int.MaxValue - 1);
        RuleFor(x => x.Note).NotEmpty().MaximumLength(2000);
    }
}
