using System.Net;
using System.Net.Sockets;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Application.Common;

namespace FarmMonitoring.Infrastructure;

public sealed class GoogleMapsLinkResolver(Func<HttpClient> createClient) : ISiteVisitMapResolver
{
    public const string ClientName = "SiteVisitGoogleMaps";
    private const string MissingPin = "Không xác định được tọa độ từ liên kết. Vui lòng mở Google Maps, thả ghim tại vị trí cần lưu và sao chép lại liên kết chia sẻ.";

    public async Task<SiteVisitMapReference> ResolveAsync(string? text, CancellationToken ct)
    {
        var original = SiteVisitMapLink.Parse(text);
        var current = original;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        using var http = createClient();
        try
        {
            for (var hop = 0; hop < 4 && new Uri(current.Url).IdnHost == "maps.app.goo.gl"; hop++)
            {
                var url = new Uri(current.Url);
                using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                if (response.StatusCode is not (HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther
                    or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect)
                    || response.Headers.Location is not { } location || !Uri.TryCreate(url, location, out var target))
                    break;
                current = SiteVisitMapLink.Parse(target.AbsoluteUri);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new SiteVisitMapLinkException("Google Maps phản hồi quá thời gian. Vui lòng thử lại.", MapLinkFailure.Timeout);
        }
        catch (HttpRequestException)
        {
            throw new SiteVisitMapLinkException("Không mở được liên kết Google Maps. Vui lòng kiểm tra liên kết và thử lại.", MapLinkFailure.Connection);
        }
        return current.Destination is { IsValid: true } coordinates
            ? original with { Destination = coordinates }
            : throw new SiteVisitMapLinkException(MissingPin, MapLinkFailure.MissingPin);
    }

    public static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken ct)
    {
        if (context.DnsEndPoint.Host != "maps.app.goo.gl" || context.DnsEndPoint.Port != 443)
            throw new HttpRequestException("Unexpected Maps redirect host.");
        var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, AddressFamily.InterNetwork, ct);
        if (addresses.Length == 0 || addresses.Any(address => !IsPublicIpv4(address)))
            throw new HttpRequestException("Unsafe Maps DNS response.");
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        try
        {
            await socket.ConnectAsync(addresses, context.DnsEndPoint.Port, ct);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private static bool IsPublicIpv4(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        return bytes is [var a, var b, var c, _] && a is > 0 and < 224
            && a is not (10 or 127)
            && !(a == 100 && b is >= 64 and <= 127)
            && !(a == 169 && b == 254)
            && !(a == 172 && b is >= 16 and <= 31)
            && !(a == 192 && (b is 0 or 168 || (b == 88 && c == 99)))
            && !(a == 198 && (b is 18 or 19 || (b == 51 && c == 100)))
            && !(a == 203 && b == 0 && c == 113);
    }
}
