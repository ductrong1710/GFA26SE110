using System.Text.Json.Serialization;

namespace FarmMonitoring.Application.Features.CropFlex;

[JsonNumberHandling(JsonNumberHandling.Strict)]
public sealed record CropFlexTerms(int PackageRateBps, int SupportRateBps, int SupportMultiplier);
