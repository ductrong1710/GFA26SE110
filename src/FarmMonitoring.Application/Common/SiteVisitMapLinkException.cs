namespace FarmMonitoring.Application.Common;

public sealed class SiteVisitMapLinkException(string message, MapLinkFailure failure = MapLinkFailure.InvalidLink) : Exception(message)
{
    public MapLinkFailure Failure { get; } = failure;
}

public enum MapLinkFailure { InvalidLink, MissingPin, Timeout, Connection }
