namespace FarmMonitoring.Infrastructure;

public sealed class RentalDocumentSettings
{
    public const string DemonstrationTaxId = "0000000000";
    public bool Demonstration { get; set; }

    internal static string? TaxIdForDisplay(string? taxId, bool demonstration = false)
    {
        var value = taxId?.Trim();
        if (demonstration && value == DemonstrationTaxId) return value;
        return string.IsNullOrEmpty(value) || value.All(character => character == '0') ? null : value;
    }
}
