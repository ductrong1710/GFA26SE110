using System.Net;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;

namespace FarmMonitoring.IntegrationTests;

public sealed class RecoveryProxyTests
{
    private const string TrustedProxy = "172.29.253.2";

    [Fact]
    public async Task Only_the_configured_proxy_can_select_the_recovery_ip_budget()
    {
        await using var fixture = new ApiFactory { SeedAccounts = false };
        await fixture.InitializeAsync();
        await using var host = fixture.WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ForwardedHeaders:Enabled"] = "true",
                ["ForwardedHeaders:KnownProxies:0"] = TrustedProxy
            })));

        for (var i = 0; i < 30; i++)
            Assert.Equal(200, await RequestAsync(host.Server, TrustedProxy, "192.0.2.10"));
        Assert.Equal(429, await RequestAsync(host.Server, "::ffff:" + TrustedProxy, "192.0.2.10"));
        Assert.Equal(200, await RequestAsync(host.Server, TrustedProxy, "192.0.2.11"));

        const string untrustedPeer = "172.29.253.4";
        for (var i = 0; i < 30; i++)
            Assert.Equal(200, await RequestAsync(host.Server, untrustedPeer, $"198.51.100.{i + 1}"));
        Assert.Equal(429, await RequestAsync(host.Server, untrustedPeer, "198.51.100.42"));
        Assert.Equal(200, await RequestAsync(host.Server, "172.29.253.5", "192.0.2.10"));

        for (var i = 0; i < 30; i++)
            Assert.Equal(200, await RequestAsync(host.Server, "127.0.0.1", $"203.0.113.{i + 1}"));
        Assert.Equal(429, await RequestAsync(host.Server, "127.0.0.1", "203.0.113.42"));
    }

    private static async Task<int> RequestAsync(TestServer server, string peer, string claimedAddress)
    {
        using var body = new MemoryStream(Encoding.UTF8.GetBytes("{\"email\":\"unknown@example.test\"}"));
        var response = await server.SendAsync(context =>
        {
            context.Connection.RemoteIpAddress = IPAddress.Parse(peer);
            context.Request.Method = "POST";
            context.Request.Path = "/api/auth/forgot-password";
            context.Request.ContentType = "application/json";
            context.Request.ContentLength = body.Length;
            context.Request.Body = body;
            context.Request.Headers["X-Forwarded-For"] = claimedAddress;
            context.Request.Headers["CF-Connecting-IP"] = claimedAddress;
        });
        return response.Response.StatusCode;
    }
}
