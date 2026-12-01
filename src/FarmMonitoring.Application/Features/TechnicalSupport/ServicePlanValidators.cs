using FluentValidation;

namespace FarmMonitoring.Application.Features.TechnicalSupport;
public sealed class ProposeServicePlanValidator : AbstractValidator<ProposeServicePlan>
{
    public ProposeServicePlanValidator()
    {
        RuleFor(x => x.ExpectedRevision).InclusiveBetween(1, int.MaxValue - 1);
        RuleFor(x => x.Note).NotEmpty().MaximumLength(2000); // Existing note stores diagnosis/proposed work.
        RuleFor(x => x.HandlingType).Must(x => x is "MAINTENANCE" or "REPAIR" or "REPLACEMENT");
        RuleFor(x => x.SupersedesId).GreaterThan(0).When(x => x.SupersedesId.HasValue);
        RuleFor(x => x.SensorNodeId).GreaterThan(0).When(x => x.SensorNodeId.HasValue);
        RuleFor(x => x.UavId).GreaterThan(0).When(x => x.UavId.HasValue);
        RuleFor(x => x.GatewayId).GreaterThan(0).When(x => x.GatewayId.HasValue);
        RuleFor(x => x.Lines).NotNull().Must(x => x is null || x.Length <= 100);
    }
}
public sealed class ReviewServicePlanValidator : AbstractValidator<ReviewServicePlan>
{
    public ReviewServicePlanValidator()
    {
        RuleFor(x => x.ExpectedRevision).InclusiveBetween(1, int.MaxValue - 1);
        RuleFor(x => x.Note).NotEmpty().MaximumLength(2000);
        RuleFor(x => x.Lines).Must(x => x is null || x.Length <= 100);
    }
}
