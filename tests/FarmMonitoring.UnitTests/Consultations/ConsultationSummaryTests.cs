using FarmMonitoring.Application.Features.Consultations;

namespace FarmMonitoring.UnitTests;

public sealed class ConsultationSummaryTests
{
    [Theory]
    [InlineData(null, "Approved", "Approved")]
    [InlineData("COMPLETED", "Approved", "Approved")]
    [InlineData("COMPLETED", null, "SURVEY_COMPLETED")]
    [InlineData("RETURNING", "Approved", "RETURNING")]
    [InlineData(null, null, "IN_PROGRESS")]
    public void Display_status_combines_survey_and_report(string? work, string? report, string expected)
    {
        var row = new ConsultationSummary(1, "Test", "IN_PROGRESS", DateTimeOffset.UtcNow, OnlineReportStatus: report)
            { SiteVisitWorkStatus = work };
        Assert.Equal(expected, row.DisplayStatus);
        Assert.Equal("CANCELLED", (row with { Status = "CANCELLED" }).DisplayStatus);
    }
}
