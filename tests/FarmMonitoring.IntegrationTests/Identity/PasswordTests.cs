using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Collections.Concurrent;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.IntegrationTests;

public sealed class PasswordTests : IAsyncLifetime
{
    private readonly ApiFactory factory = new();
    private readonly Mailbox mail = new();
    private HttpClient client = null!;
    private const string Old = "Test-password-123!";
    private const string New = "Changed-password-456!";
    internal sealed class Mailbox : IEmailSender
    {
        public ConcurrentQueue<EmailMessage> Messages { get; } = new();
        public SemaphoreSlim Received { get; } = new(0);
        public TaskCompletionSource? Hold { get; set; }
        public async Task SendAsync(EmailMessage message, CancellationToken ct)
        {
            Messages.Enqueue(message); Received.Release();
            if (Hold is not null) await Hold.Task.WaitAsync(ct);
        }
    }
    public async Task InitializeAsync()
    {
        await factory.InitializeAsync();
        client = factory.WithWebHostBuilder(b => {
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string,string?> {
                ["Email:Enabled"]="true", ["Email:Host"]="localhost", ["Email:FromAddress"]="test@example.com"
            }));
            b.ConfigureServices(s => s.AddSingleton<IEmailSender>(mail));
        }).CreateClient();
    }
    public async Task DisposeAsync() { client.Dispose(); await factory.DisposeAsync(); }
    private async Task<string> ResetToken()
    {
        Assert.True(await mail.Received.WaitAsync(TimeSpan.FromSeconds(5)));
        var message = Assert.Single(mail.Messages);
        Assert.Equal("owner@example.com", message.Recipient);
        Assert.Equal("Mã khôi phục mật khẩu SmartFarm", message.Subject);
        Assert.Contains("15 phút", message.Body);
        Assert.True(WebUtility.HtmlDecode(message.HtmlBody)?.Contains("MÃ KHÔI PHỤC") == true);
        return RecoveryCode(message);
    }
    internal static string RecoveryCode(EmailMessage message) =>
        Regex.Match(message.Body, @"(?m)^([0-9]{6})\r?$").Groups[1].Value;
    private async Task<JsonElement> Login(string password = Old)
    {
        var response = await client.PostAsJsonAsync("/api/auth/login", new {email="owner@example.com",password});
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
    }
    [Fact] public async Task Change_requires_current_password_and_revokes_old_sessions()
    {
        Assert.Equal(HttpStatusCode.Unauthorized,(await client.PostAsJsonAsync("/api/auth/change-password",new {currentPassword=Old,newPassword=New})).StatusCode);
        var login=await Login();
        client.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",login.GetProperty("accessToken").GetString());
        Assert.Equal(HttpStatusCode.BadRequest,(await client.PostAsJsonAsync("/api/auth/change-password",new {currentPassword="wrong",newPassword=New})).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await client.PostAsJsonAsync("/api/auth/change-password",new {currentPassword=Old,newPassword="Ab1!x"})).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await client.PostAsJsonAsync("/api/auth/change-password",new {currentPassword=Old,newPassword="Ab1!xy"})).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,(await client.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,(await client.PostAsJsonAsync("/api/auth/refresh",new {refreshToken=login.GetProperty("refreshToken").GetString()})).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,(await client.PostAsJsonAsync("/api/auth/login",new {email="owner@example.com",password=Old})).StatusCode);
        var fresh=await Login("Ab1!xy");
        Assert.Equal(HttpStatusCode.OK,(await client.PostAsJsonAsync("/api/auth/refresh",new {refreshToken=fresh.GetProperty("refreshToken").GetString()})).StatusCode);
    }
    [Fact] public async Task Reset_is_private_single_use_and_revokes_sessions()
    {
        var login=await Login();
        var known=await client.PostAsJsonAsync("/api/auth/forgot-password",new {email=" OWNER@example.com "});
        var unknown=await client.PostAsJsonAsync("/api/auth/forgot-password",new {email="missing@example.com"});
        Assert.Equal(HttpStatusCode.OK,known.StatusCode);
        Assert.Equal(await known.Content.ReadAsStringAsync(),await unknown.Content.ReadAsStringAsync());
        var token=await ResetToken();
        Assert.DoesNotContain(token,await known.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.BadRequest,(await client.PostAsJsonAsync("/api/auth/reset-password",new {email="owner@example.com",token,newPassword="Ab1!x"})).StatusCode);
        var reset=await client.PostAsJsonAsync("/api/auth/reset-password",new {email="owner@example.com",token,newPassword="Ab1!xy"});
        Assert.Equal(HttpStatusCode.OK,reset.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await client.PostAsJsonAsync("/api/auth/reset-password",new {email="owner@example.com",token,newPassword=Old})).StatusCode);
        client.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",login.GetProperty("accessToken").GetString());
        Assert.Equal(HttpStatusCode.Unauthorized,(await client.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,(await client.PostAsJsonAsync("/api/auth/refresh",new {refreshToken=login.GetProperty("refreshToken").GetString()})).StatusCode);
        await Login("Ab1!xy");
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task Create_rejects_admin_role_including_mixed_roles(bool mixed)
    {
        var response=await client.PostAsJsonAsync("/api/auth/login",new {email="admin@example.com",password=Old});
        var login=(await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        client.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",login.GetProperty("accessToken").GetString());
        Assert.Equal(HttpStatusCode.BadRequest,(await client.PostAsJsonAsync("/api/users",new {email="new@example.com",fullName="New",password=Old,roles=mixed?new[]{"FarmOwner","FarmAdministrator"}:new[]{"FarmAdministrator"}})).StatusCode);
    }

    [Fact] public async Task Reset_rejects_expired_tokens_and_limits_email_resends()
    {
        await client.PostAsJsonAsync("/api/auth/forgot-password",new {email="owner@example.com"});
        await client.PostAsJsonAsync("/api/auth/forgot-password",new {email="owner@example.com"});
        await client.PostAsJsonAsync("/api/auth/forgot-password",new {email="disabled@example.com"});
        var token=await ResetToken();
        await using var scope=factory.Services.CreateAsyncScope();
        var db=scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user=await db.Users.SingleAsync(x=>x.Email=="owner@example.com");
        Assert.NotEqual(token, user.PasswordResetHash);
        Assert.NotEqual(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))), user.PasswordResetHash);
        Assert.Equal(64,user.PasswordResetHash!.Length);
        user.PasswordResetExpiresAt=DateTimeOffset.UtcNow.AddSeconds(-1);
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.BadRequest,(await client.PostAsJsonAsync("/api/auth/reset-password",new {email="owner@example.com",token,newPassword=New})).StatusCode);
        await Login();
    }

    [Fact] public async Task Concurrent_reset_consumes_token_exactly_once()
    {
        await client.PostAsJsonAsync("/api/auth/forgot-password",new {email="owner@example.com"});
        var token=await ResetToken();
        var results=await Task.WhenAll(Enumerable.Range(0,2).Select(_=>client.PostAsJsonAsync("/api/auth/reset-password",new {email="owner@example.com",token,newPassword=New})));
        Assert.Single(results,x=>x.StatusCode==HttpStatusCode.OK);
        Assert.Single(results,x=>x.StatusCode==HttpStatusCode.BadRequest);
    }

    [Theory]
    [InlineData("forgot-password", "{}")]
    [InlineData("forgot-password", "{\"email\":\"bad\"}")]
    [InlineData("reset-password", "{}")]
    [InlineData("reset-password", "{\"token\":\"invalid\",\"newPassword\":\"Changed-password-456!\"}")]
    public async Task Invalid_password_requests_return_400(string route,string json)
    {
        Assert.Equal(HttpStatusCode.BadRequest,(await client.PostAsync("/api/auth/"+route,new StringContent(json,System.Text.Encoding.UTF8,"application/json"))).StatusCode);
    }

    [Fact] public async Task Forgot_response_does_not_wait_for_smtp()
    {
        mail.Hold=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            var response=client.PostAsJsonAsync("/api/auth/forgot-password",new {email="owner@example.com"});
            Assert.True(await mail.Received.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.Equal(HttpStatusCode.OK,(await response.WaitAsync(TimeSpan.FromSeconds(2))).StatusCode);
        }
        finally { mail.Hold.SetResult(); }
    }

    [Fact] public async Task Concurrent_refresh_and_reset_never_preserve_an_old_session()
    {
        var login=await Login();
        await client.PostAsJsonAsync("/api/auth/forgot-password",new {email="owner@example.com"});
        var token=await ResetToken();
        var reset=client.PostAsJsonAsync("/api/auth/reset-password",new {email="owner@example.com",token,newPassword=New});
        var refresh=client.PostAsJsonAsync("/api/auth/refresh",new {refreshToken=login.GetProperty("refreshToken").GetString()});
        await Task.WhenAll(reset,refresh);
        Assert.Equal(HttpStatusCode.OK,(await reset).StatusCode);
        var refreshed=await refresh;
        Assert.Contains(refreshed.StatusCode,new[]{HttpStatusCode.OK,HttpStatusCode.Unauthorized});
        if (refreshed.IsSuccessStatusCode)
        {
            var data=(await refreshed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
            client.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",data.GetProperty("accessToken").GetString());
            Assert.Equal(HttpStatusCode.Unauthorized,(await client.GetAsync("/api/auth/me")).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized,(await client.PostAsJsonAsync("/api/auth/refresh",new {refreshToken=data.GetProperty("refreshToken").GetString()})).StatusCode);
        }
    }

    [Fact] public async Task Change_invalidates_an_outstanding_reset_token()
    {
        var login=await Login();
        await client.PostAsJsonAsync("/api/auth/forgot-password",new {email="owner@example.com"});
        var token=await ResetToken();
        client.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",login.GetProperty("accessToken").GetString());
        Assert.Equal(HttpStatusCode.BadRequest,(await client.PostAsJsonAsync("/api/auth/change-password",new {currentPassword=Old,newPassword="Ab1!x"})).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await client.PostAsJsonAsync("/api/auth/change-password",new {currentPassword=Old,newPassword=New})).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await client.PostAsJsonAsync("/api/auth/reset-password",new {email="owner@example.com",token,newPassword=Old})).StatusCode);
    }

    [Fact] public async Task Reissuing_after_cooldown_invalidates_previous_token()
    {
        await client.PostAsJsonAsync("/api/auth/forgot-password",new {email="owner@example.com"});
        var oldToken=await ResetToken();
        await using (var scope=factory.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Users.Where(x=>x.Email=="owner@example.com")
                .ExecuteUpdateAsync(s=>s.SetProperty(x=>x.PasswordResetRequestedAt,DateTimeOffset.UtcNow.AddMinutes(-2)));
        await client.PostAsJsonAsync("/api/auth/forgot-password",new {email="owner@example.com"});
        Assert.True(await mail.Received.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(2, mail.Messages.Count);
        var reissued = mail.Messages.Last();
        Assert.Equal("owner@example.com", reissued.Recipient);
        Assert.Equal("Mã khôi phục mật khẩu SmartFarm", reissued.Subject);
        Assert.Contains("15 phút", reissued.Body);
        var newToken = RecoveryCode(reissued);
        Assert.Equal(HttpStatusCode.BadRequest,(await client.PostAsJsonAsync("/api/auth/reset-password",new {email="owner@example.com",token=oldToken,newPassword=New})).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await client.PostAsJsonAsync("/api/auth/reset-password",new {email="owner@example.com",token=newToken,newPassword=New})).StatusCode);
    }

    [Fact]
    public async Task Five_concurrent_mismatches_invalidate_the_code_without_locking_login()
    {
        await client.PostAsJsonAsync("/api/auth/forgot-password", new { email = "owner@example.com" });
        var code = await ResetToken();
        var wrong = code == "000001" ? "000002" : "000001";
        async Task<HttpStatusCode> Verify(string candidate)
        {
            using var response = await client.PostAsJsonAsync("/api/auth/reset-password",
                new { email = "owner@example.com", token = candidate, newPassword = New });
            return response.StatusCode;
        }

        Assert.All(await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Verify(wrong))),
            status => Assert.Equal(HttpStatusCode.BadRequest, status));
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var afterFour = await db.Users.AsNoTracking().SingleAsync(x => x.Email == "owner@example.com");
        Assert.Equal(4, afterFour.RecoveryCodeFailures);
        Assert.True(afterFour.PasswordResetExpiresAt > DateTimeOffset.UtcNow);
        Assert.Equal(HttpStatusCode.BadRequest, await Verify(wrong));
        Assert.Equal(HttpStatusCode.BadRequest, await Verify(code));
        var afterFive = await db.Users.AsNoTracking().SingleAsync(x => x.Email == "owner@example.com");
        Assert.Equal(5, afterFive.RecoveryCodeFailures);
        Assert.True(afterFive.PasswordResetExpiresAt <= DateTimeOffset.UtcNow);
        await Login();
    }

    [Fact]
    public async Task Account_has_a_rolling_issuance_limit_and_resend_keeps_the_failure_window()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await db.Users.SingleAsync(x => x.Email == "owner@example.com");
        var repository = scope.ServiceProvider.GetRequiredService<IPasswordRecoveryRepository>();
        var hasher = scope.ServiceProvider.GetRequiredService<IRecoveryCodeHasher>();
        async Task<int?> Issue(string code)
        {
            var current = await db.Users.AsTracking().SingleAsync(x => x.Id == user.Id);
            return await repository.IssueAsync(current, hasher.Hash(current, code), TimeSpan.FromSeconds(5), default);
        }
        Task PassCooldown() => db.Users.Where(x => x.Id == user.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.PasswordResetRequestedAt, DateTimeOffset.UtcNow.AddMinutes(-2)));

        Assert.NotNull(await Issue("001001"));
        Assert.Null(await Issue("001002"));
        using var invalid = await client.PostAsJsonAsync("/api/auth/reset-password",
            new { email = user.Email, token = "001009", newPassword = New });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        db.ChangeTracker.Clear();
        await PassCooldown();
        Assert.NotNull(await Issue("001002"));
        await PassCooldown();
        Assert.NotNull(await Issue("001003"));
        await PassCooldown();
        Assert.Null(await Issue("001004"));
        var latest = await db.Users.AsNoTracking().SingleAsync(x => x.Id == user.Id);
        Assert.Equal(1, latest.RecoveryWindowFailures);
        Assert.Equal(0, latest.RecoveryCodeFailures);
        Assert.Equal(hasher.Hash(latest, "001003"), latest.PasswordResetHash);
    }

    [Fact]
    public async Task Leading_zero_code_requires_its_email_and_legacy_token_remains_usable_until_expiry()
    {
        const string code = "001234";
        var legacy = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var user = await db.Users.SingleAsync(x => x.Email == "owner@example.com");
            user.PasswordResetHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(legacy)));
            user.PasswordResetExpiresAt = DateTimeOffset.UtcNow.AddMinutes(15);
            user.PasswordResetRequestedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
        }
        using var oldReset = await client.PostAsJsonAsync("/api/auth/reset-password", new { token = legacy, newPassword = New });
        Assert.Equal(HttpStatusCode.OK, oldReset.StatusCode);

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var user = await db.Users.SingleAsync(x => x.Email == "owner@example.com");
            user.PasswordResetHash = scope.ServiceProvider.GetRequiredService<IRecoveryCodeHasher>().Hash(user, code);
            user.PasswordResetExpiresAt = DateTimeOffset.UtcNow.AddMinutes(15);
            user.RecoveryCodeFailures = 0;
            await db.SaveChangesAsync();
        }
        using var wrong = await client.PostAsJsonAsync("/api/auth/reset-password",
            new { email = "missing@example.test", token = code, newPassword = Old });
        using var correct = await client.PostAsJsonAsync("/api/auth/reset-password",
            new { email = " OWNER@example.com ", token = code, newPassword = Old });
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        Assert.Equal(HttpStatusCode.OK, correct.StatusCode);
    }

    [Fact]
    public async Task Recovery_request_budget_is_shared_by_addresses_on_the_same_connection()
    {
        for (var i = 0; i < 30; i++)
        {
            using var response = await client.PostAsJsonAsync("/api/auth/forgot-password",
                new { email = $"unknown-{i}@example.test" });
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
        using var rejected = await client.PostAsJsonAsync("/api/auth/forgot-password",
            new { email = "owner@example.com" });
        Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
        Assert.Empty(mail.Messages);
    }
}
