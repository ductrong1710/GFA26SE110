using FarmMonitoring.Api.Contracts;
using FarmMonitoring.Api.Extensions;
using FarmMonitoring.Api.Middleware;
using FarmMonitoring.Infrastructure;
using FarmMonitoring.Infrastructure.BackgroundJobs;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.AspNetCore.HttpOverrides;
using System.Net;
using System.Threading.RateLimiting;

var local = EnvironmentFile.Read(EnvironmentFile.FindApiDirectory());
var localEnvironment = local.GetValueOrDefault("DOTNET_ENVIRONMENT") ?? local.GetValueOrDefault("ASPNETCORE_ENVIRONMENT");
// The host chooses its environment before loading appsettings and user secrets.
// Prepending this fallback keeps explicit command-line arguments authoritative.
if (localEnvironment is not null && Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT") is null
    && Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") is null)
    args = [$"--environment={localEnvironment}", .. args];

var builder = WebApplication.CreateBuilder(args);
var testing = SmtpEmailSender.IsTestProcess(builder.Environment);
if (testing)
{
    foreach (var key in local.Keys.Where(key => key.StartsWith("Email:", StringComparison.OrdinalIgnoreCase)
        || key.StartsWith("PayOS:", StringComparison.OrdinalIgnoreCase)
        || key.StartsWith("ConnectionStrings:", StringComparison.OrdinalIgnoreCase)).ToArray())
        local.Remove(key);
}
EnvironmentFile.AddTo(builder.Configuration, local);
// Keep automated fixtures and deployed environments out of the developer's protected store.
if (!testing && builder.Environment.IsDevelopment() && builder.Configuration["DeviceBootstrap:Directory"] is null)
{
    var profile = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    if (Path.IsPathFullyQualified(profile))
        builder.Configuration["DeviceBootstrap:Directory"] = Path.Combine(profile, "SmartFarm", "Development", "DeviceBootstrap");
}
if (testing)
{
    var smtpPort = Environment.GetEnvironmentVariable("SMARTFARM_TEST_SMTP_PORT");
    if (smtpPort is not null && (!int.TryParse(smtpPort, out var port) || port is < 1 or > 65535))
        throw new InvalidOperationException("SMARTFARM_TEST_SMTP_PORT must identify the local test mailbox.");
    builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["Email:Enabled"] = smtpPort is null ? "false" : "true",
        ["Email:WorkerEnabled"] = smtpPort is null ? "false" : "true",
        ["Email:Host"] = "127.0.0.1", ["Email:Port"] = smtpPort ?? "1",
        ["Email:FromAddress"] = "farm@example.test", ["Email:EnableSsl"] = "false",
        ["Email:Username"] = "", ["Email:Password"] = "",
        ["Email:IntervalSeconds"] = "1", ["Email:BatchSize"] = "50", ["Email:TimeoutSeconds"] = "5",
        ["Email:ConsultationAppUrl"] = smtpPort is null ? "" : "http://127.0.0.1:5179",
        ["Email:AllowLoopbackAccountSetup"] = "true"
    });
    builder.Services.PostConfigure<PayOsSettings>(options =>
    {
        options.ClientId = "";
        options.ApiKey = "";
        options.ChecksumKey = "";
    });
    builder.Services.AddOptions<DatabaseOptions>().Validate(
        options => options.IsTestConnection(), "Testing requires a dedicated loopback PostgreSQL database.");
}

builder.Services.AddOptions<ForwardedHeadersOptions>()
    .Configure<IConfiguration>((options, configuration) =>
    {
        if (!configuration.GetValue<bool>("ForwardedHeaders:Enabled")) return;
        var trustedProxies = configuration.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>() ?? [];
        if (trustedProxies.Length == 0)
            throw new InvalidOperationException("ForwardedHeaders:KnownProxies must contain at least one trusted proxy address when forwarded headers are enabled.");

        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor;
        options.ForwardLimit = 1;
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
        foreach (var proxy in trustedProxies)
            options.KnownProxies.Add(IPAddress.Parse(proxy));
    });

builder.Services.AddInfrastructure(builder.Configuration, builder.Environment.IsDevelopment(),
    demonstrationEnvironment: builder.Environment.IsEnvironment("Demo") || builder.Environment.IsEnvironment("Testing"));
builder.Services.AddHostedService<OfficialDriverSeeder>();
builder.Services.AddApiServices();
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("pi-discovery", context => RecoveryIpLimit(context, 900));
    options.AddPolicy("pi-pairing", context => RecoveryIpLimit(context, 300));
    options.AddPolicy("recovery-issue", context => RecoveryIpLimit(context, 30));
    options.AddPolicy("recovery-verify", context => RecoveryIpLimit(context, 100));
});
builder.Services.AddCors(options => options.AddPolicy("Frontend", policy =>
{
    var origins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
    policy.WithOrigins(origins.Where(origin => !string.IsNullOrWhiteSpace(origin)).ToArray())
        .WithMethods("GET", "POST", "PUT", "PATCH", "DELETE", "OPTIONS")
        .WithHeaders("Authorization", "Content-Type");
}));

var app = builder.Build();
if (testing && Guid.TryParseExact(Environment.GetEnvironmentVariable("SMARTFARM_TEST_RUN_ID"), "N", out var testRunId))
{
    app.Use(async (context, next) =>
    {
        context.Response.Headers["X-SmartFarm-Test-Run"] = testRunId.ToString("N");
        await next(context);
    });
}
if (app.Configuration.GetValue<bool>("ForwardedHeaders:Enabled")) app.UseForwardedHeaders();
app.UseMiddleware<ExceptionHandlingMiddleware>();
app.UseStatusCodePages(async context =>
{
    var http = context.HttpContext;
    await http.Response.WriteAsJsonAsync(ApiError.Create(http, http.Response.StatusCode switch
    {
        404 => "Không tìm thấy tài nguyên.",
        405 => "Phương thức yêu cầu không được phép.",
        415 => "Định dạng nội dung không được hỗ trợ.",
        429 => "Có quá nhiều yêu cầu. Vui lòng thử lại sau.",
        _ => "Không thể hoàn tất yêu cầu."
    }));
});
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<DevelopmentAdminSeeder>().SeedAsync(
        app.Configuration["SEED_ADMIN_EMAIL"], app.Configuration["SEED_ADMIN_PASSWORD"], app.Lifetime.ApplicationStopping);
}
if (builder.Configuration.GetValue<bool?>("HttpsRedirection:Enabled") ?? !app.Environment.IsDevelopment())
    app.UseHttpsRedirection();
app.UseRouting();
app.UseCors("Frontend");
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.Run();

static RateLimitPartition<string> RecoveryIpLimit(HttpContext context, int limit)
{
    var address = context.Connection.RemoteIpAddress;
    if (address?.IsIPv4MappedToIPv6 == true) address = address.MapToIPv4();
    return RateLimitPartition.GetSlidingWindowLimiter(address?.ToString() ?? "unknown", _ => new()
    {
        PermitLimit = limit,
        Window = TimeSpan.FromMinutes(5),
        SegmentsPerWindow = 5,
        QueueLimit = 0
    });
}

public partial class Program;
