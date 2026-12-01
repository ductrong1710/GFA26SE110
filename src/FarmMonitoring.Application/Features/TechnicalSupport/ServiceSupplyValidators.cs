using FluentValidation;

namespace FarmMonitoring.Application.Features.TechnicalSupport;
public sealed class SupplyRequestValidator : AbstractValidator<SupplyRequest>
{
    public SupplyRequestValidator()
    {
        RuleFor(x => x.ExpectedRevision).InclusiveBetween(1, int.MaxValue - 1);
        RuleFor(x => x.PlanId).GreaterThan(0);
        RuleFor(x => x.Note).NotEmpty().MaximumLength(2000);
    }
}
public sealed class SupplyDecisionValidator : AbstractValidator<SupplyDecision>
{
    public SupplyDecisionValidator()
    {
        RuleFor(x => x.ExpectedRevision).InclusiveBetween(1, int.MaxValue - 1);
        RuleFor(x => x.Note).NotEmpty().MaximumLength(2000);
    }
}
