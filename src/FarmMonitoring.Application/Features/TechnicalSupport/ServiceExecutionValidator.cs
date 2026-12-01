using FluentValidation;

namespace FarmMonitoring.Application.Features.TechnicalSupport;
public sealed class ExecuteServicePlanValidator : AbstractValidator<ExecuteServicePlan>
{
    public ExecuteServicePlanValidator()
    {
        RuleFor(x => x.ExpectedRevision).InclusiveBetween(1, int.MaxValue - 1);
        RuleFor(x => x.SignedAgreement).NotNull().NotEmpty();
    }
}
