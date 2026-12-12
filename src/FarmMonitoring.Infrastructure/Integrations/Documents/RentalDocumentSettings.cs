namespace FarmMonitoring.Infrastructure;

public sealed class RentalDocumentSettings
{
    public bool Demonstration { get; set; } = true;

    internal static string? TaxIdForDisplay(string? taxId)
    {
        var value = taxId?.Trim();
        return string.IsNullOrEmpty(value) || value.All(character => character == '0') ? null : value;
    }
}
