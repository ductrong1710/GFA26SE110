namespace FarmMonitoring.Application.Interfaces;

public interface IConsultationAddressSearch
{
    Task<IReadOnlyList<ConsultationAddressMatch>> SearchAsync(string query, CancellationToken ct);
}

public sealed record ConsultationAddressMatch(string Name, string Address, double Latitude, double Longitude, double[]? Extent);

public enum AddressSearchFailure { Unavailable, Busy, Upstream, Timeout }

public sealed class AddressSearchException(AddressSearchFailure failure) : Exception
{
    public AddressSearchFailure Failure { get; } = failure;
}
