using System.Globalization;
using FluentValidation;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Application.Common;

namespace FarmMonitoring.Application.Features.Consultations;

public sealed record SiteVisitCoordinates(decimal Latitude, decimal Longitude)
{
    public bool IsValid => Latitude is >= -90 and <= 90 && Longitude is >= -180 and <= 180
        && (Latitude != 0 || Longitude != 0);
}

public sealed record SiteVisitMapReference(string Url, SiteVisitCoordinates? Destination);

public static class SiteVisitMapLink
{
    public static SiteVisitMapReference Parse(string? text)
    {
        var candidate = text?.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault(word => word.StartsWith("https://", StringComparison.OrdinalIgnoreCase));
        string url;
        try { url = SiteVisitPricing.ValidateMapsUrl(candidate); }
        catch (ValidationException) { throw new SiteVisitMapLinkException("Liên kết Google Maps không hợp lệ."); }
        var uri = new Uri(url);
        var parameters = System.Web.HttpUtility.ParseQueryString(uri.Query);
        if (parameters["query_place_id"] is not null) return new(url, null);
        if (parameters.GetValues("api") is ["1"] && uri.AbsolutePath.TrimEnd('/') == "/maps/search"
            && parameters.GetValues("query") is [var query])
            return new(url, ParseCoordinates(query));
        if ((uri.AbsolutePath.TrimEnd('/') == "/maps" || uri.AbsolutePath == "/")
            && parameters.GetValues("q") is [var pin])
            return new(url, ParseCoordinates(pin.StartsWith("loc:", StringComparison.Ordinal) ? pin[4..] : pin));
        const string searchPath = "/maps/search/";
        if (uri.AbsolutePath.StartsWith(searchPath, StringComparison.Ordinal))
        {
            var destination = uri.AbsolutePath[searchPath.Length..].TrimEnd('/');
            if (!destination.Contains('/'))
                return new(url, ParseCoordinates(Uri.UnescapeDataString(destination.Replace('+', ' '))));
        }
        if (uri.AbsolutePath.StartsWith("/maps/place/", StringComparison.Ordinal))
        {
            var path = Uri.UnescapeDataString(uri.AbsolutePath);
            var pins = System.Text.RegularExpressions.Regex.Matches(path,
                @"!3d(-?[0-9]+(?:\.[0-9]+)?)!4d(-?[0-9]+(?:\.[0-9]+)?)(?=!|/|$)");
            if (pins.Count == 1) return new(url, ParseCoordinates(pins[0].Groups[1].Value + "," + pins[0].Groups[2].Value));
        }
        return new(url, null);
    }

    private static SiteVisitCoordinates? ParseCoordinates(string value)
    {
        var parts = value.Split(',');
        if (parts.Length != 2
            || !decimal.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var latitude)
            || !decimal.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var longitude))
            return null;
        var coordinates = new SiteVisitCoordinates(latitude, longitude);
        if (!coordinates.IsValid) throw new SiteVisitMapLinkException("Tọa độ điểm đến trong liên kết Google Maps không hợp lệ.");
        return coordinates;
    }
}

public sealed class SiteVisitLeadTimeSettings
{
    public bool Enabled { get; init; } = true;
}

public sealed class SiteVisitLeadTimePolicy(SiteVisitLeadTimeSettings settings)
{
    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);
    public string Version => "AE-HOURS-v1";
    public bool Enabled => settings.Enabled;

    public void ApplySchedule(SiteVisitProposal proposal, decimal? preparationHours, DateTimeOffset now)
    {
        if (proposal.ProposedAt is not { } appointment || appointment <= now)
            throw new ValidationException("Hãy chọn giờ khảo sát trong tương lai.");
        if (proposal.DrivingDurationSeconds is not > 0)
            throw new ValidationException("Cần thời gian lái xe gốc từ OSRM để tính hạn thanh toán.");
        if (preparationHours is not > 0)
            throw new ValidationException("Nhập thời gian chuẩn bị lớn hơn 0.");
        // Check bounds before converting hours to seconds or subtracting ticks.
        var available = (appointment - now).Ticks;
        if (preparationHours > (decimal)available / TimeSpan.TicksPerHour)
            throw new ValidationException("Không còn đủ thời gian chuẩn bị và di chuyển trước giờ hẹn.");
        var preparationSeconds = preparationHours.Value * 3600m;
        var totalTicks = TotalLeadTimeTicks(preparationSeconds, proposal.DrivingDurationSeconds.Value);
        if (totalTicks >= available)
            throw new ValidationException("Hạn thanh toán hoặc thời điểm bắt đầu chuẩn bị đã qua. Hãy chọn giờ hẹn muộn hơn.");
        var cutoff = appointment.ToUniversalTime().AddTicks(-(long)totalTicks);

        proposal.PreparationDurationSeconds = preparationSeconds;
        proposal.LeadTimePolicyVersion = Version;
        proposal.WorkStartAt = cutoff;
        proposal.PaymentDeadlineAt = proposal.AmountVnd > 0 ? cutoff : null;
    }

    public static void ApplyReturnPlan(SiteVisitProposal proposal, int? surveyMinutes, decimal? returnSeconds)
    {
        if (surveyMinutes is not > 0 || surveyMinutes > 10080)
            throw new ValidationException("Thời lượng khảo sát phải lớn hơn 0 và không quá 7 ngày.");
        if (returnSeconds is not > 0 || returnSeconds > 604800)
            throw new ValidationException("Không tính được thời gian di chuyển chiều về. Hãy tính lại tuyến đường.");
        if (proposal.ProposedAt is not { } appointment)
            throw new ValidationException("Hãy chọn giờ hẹn khảo sát.");

        try
        {
            proposal.ExpectedReturnAt = appointment.ToUniversalTime().AddMinutes(surveyMinutes.Value)
                .AddTicks(TotalLeadTimeTicks(0m, returnSeconds.Value));
        }
        catch (ArgumentOutOfRangeException)
        {
            throw new ValidationException("Thời gian về dự kiến vượt giới hạn ngày giờ.");
        }
        proposal.SurveyDurationMinutes = surveyMinutes;
        proposal.ReturnDurationSeconds = returnSeconds;
    }

    public static bool TryResolveWorkStartAt(SiteVisitProposal proposal, out DateTimeOffset workStartAt)
    {
        if (proposal.WorkStartAt is { } stored)
        {
            workStartAt = stored.ToUniversalTime();
            return true;
        }
        if (proposal.ProposedAt is not { } appointment || proposal.PreparationDurationSeconds is not > 0m ||
            proposal.DrivingDurationSeconds is not > 0m)
        {
            workStartAt = default;
            return false;
        }
        try
        {
            workStartAt = appointment.ToUniversalTime().AddTicks(-TotalLeadTimeTicks(
                proposal.PreparationDurationSeconds.Value, proposal.DrivingDurationSeconds.Value));
            return true;
        }
        catch (ArgumentOutOfRangeException)
        {
            workStartAt = default;
            return false;
        }
        catch (OverflowException)
        {
            workStartAt = default;
            return false;
        }
    }

    public static bool NeedsNewAppointment(bool affected, DateTimeOffset? departure, DateTimeOffset now) =>
        affected && departure <= now;

    public static bool TryCalculateExpectedDepartureAt(SiteVisitProposal proposal, out DateTimeOffset expectedDepartureAt)
    {
        if (proposal.ProposedAt is not { } appointment || proposal.DrivingDurationSeconds is not > 0m)
        {
            expectedDepartureAt = default;
            return false;
        }
        try
        {
            expectedDepartureAt = appointment.ToUniversalTime().AddTicks(-TotalLeadTimeTicks(0m, proposal.DrivingDurationSeconds.Value));
            return true;
        }
        catch (ArgumentOutOfRangeException)
        {
            expectedDepartureAt = default;
            return false;
        }
        catch (OverflowException)
        {
            expectedDepartureAt = default;
            return false;
        }
    }

    private static long TotalLeadTimeTicks(decimal preparationSeconds, decimal drivingSeconds) =>
        (long)decimal.Ceiling((preparationSeconds + drivingSeconds) * TimeSpan.TicksPerSecond);

    public static DateTimeOffset CheckoutExpiry(SiteVisitProposal proposal, DateTimeOffset now)
    {
        var cutoff = PaymentCutoff(proposal);
        if (proposal.PreparationDurationSeconds is null)
        {
            // Preserve the checkout policy for legacy revisions.
            var legacyExpiry = now.AddMinutes(proposal.PaymentLinkValidityMinutes ?? 30);
            if (cutoff is null || legacyExpiry < cutoff) cutoff = legacyExpiry;
        }
        return DateTimeOffset.FromUnixTimeSeconds((cutoff ?? now).ToUnixTimeSeconds());
    }

    public static DateTimeOffset? PaymentCutoff(SiteVisitProposal proposal) =>
        proposal.PaymentDeadlineAt ?? (proposal.PaymentDeadlineDate is DateOnly date ? ExclusiveCutoff(date) : null);

    public static DateTimeOffset ExclusiveCutoff(DateOnly deadline) =>
        new DateTimeOffset(deadline.AddDays(1).ToDateTime(TimeOnly.MinValue), VietnamOffset).ToUniversalTime();
}
