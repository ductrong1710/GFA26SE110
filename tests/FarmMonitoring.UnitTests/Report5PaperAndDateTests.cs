using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.TechnicalSupport;
using FarmMonitoring.Domain.Entities;
using FluentValidation;

namespace FarmMonitoring.UnitTests;

public sealed class Report5PaperAndDateTests
{
    private const string Png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aS3sAAAAASUVORK5CYII=";
    private static EvidenceImageData Image() => new("image/png", Png);

    [Fact]
    public void TC_382_paper_accepts_one_valid_signed_image()
        => PaperEvidence.Required([Image()], "handover");

    [Fact]
    public void TC_383_paper_accepts_maximum_five_images()
        => PaperEvidence.Required(Enumerable.Range(1, 5).Select(_ => Image()).ToArray(), "handover");

    [Fact]
    public void TC_384_paper_rejects_six_images()
        => Assert.Throws<ValidationException>(() =>
            PaperEvidence.Required(Enumerable.Range(1, 6).Select(_ => Image()).ToArray(), "handover"));

    [Fact]
    public void TC_385_rental_start_rejects_unrepresentable_next_local_day()
    {
        var lastLocalDay = new DateTimeOffset(9999, 12, 31, 0, 0, 0, TimeSpan.FromHours(7));
        Assert.Throws<ArgumentOutOfRangeException>(() => OperationalRules.RentalStart(lastLocalDay));
    }
}
