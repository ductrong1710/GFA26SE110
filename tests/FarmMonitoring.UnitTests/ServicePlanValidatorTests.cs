using FarmMonitoring.Application.Features.TechnicalSupport;

namespace FarmMonitoring.UnitTests;
public sealed class ServicePlanValidatorTests
{
    [Fact]
    public void Proposal_requires_diagnosis_valid_revision_and_positive_references()
    {
        var validator = new ProposeServicePlanValidator();
        var valid = new ProposeServicePlan(1, "Inspect cracked fitting", []);
        Assert.True(validator.Validate(valid).IsValid);
        Assert.False(validator.Validate(valid with { Note = " " }).IsValid);
        Assert.False(validator.Validate(valid with { ExpectedRevision = int.MaxValue }).IsValid);
        Assert.False(validator.Validate(valid with { SupersedesId = 0 }).IsValid);
        Assert.False(validator.Validate(valid with { UavId = -1 }).IsValid);
        Assert.False(validator.Validate(valid with { HandlingType = "UNKNOWN" }).IsValid);
    }
    [Fact]
    public void Review_requires_reason_and_snapshot_exposes_covered_amount()
    {
        var validator = new ReviewServicePlanValidator();
        Assert.False(validator.Validate(new ReviewServicePlan(1, true, " ")).IsValid);
        Assert.False(validator.Validate(new ReviewServicePlan(0, true, "Review")).IsValid);
        Assert.True(validator.Validate(new ReviewServicePlan(1, true, "Verified contract")).IsValid);
        var price = new PlanPriceSnapshot(0, 0, "Labor", 2, 150, true, "Warranty", "LABOR");
        Assert.Equal(300, price.GrossVnd); Assert.Equal(300, price.WarrantyCoveredVnd); Assert.Equal(0, price.TotalVnd);
        Assert.Equal(300, (price with { Warranty = false }).TotalVnd);
    }
}
