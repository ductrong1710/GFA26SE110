using FarmMonitoring.Application.Features.Consultations;
using Microsoft.Extensions.Caching.Memory;

namespace FarmMonitoring.Api.Extensions;

internal sealed class SiteVisitRouteQuotes : ISiteVisitRouteQuotes, IDisposable
{
    private readonly MemoryCache cache = new(new MemoryCacheOptions { SizeLimit = 256 });

    public Guid Store(SiteVisitRouteQuote quote)
    {
        var id = Guid.NewGuid();
        cache.Set(id, quote, new MemoryCacheEntryOptions
        {
            Size = 1,
            AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(30)
        });
        return id;
    }

    public SiteVisitRouteQuote? Find(Guid id) => cache.Get<SiteVisitRouteQuote>(id);

    public void Dispose() => cache.Dispose();
}
