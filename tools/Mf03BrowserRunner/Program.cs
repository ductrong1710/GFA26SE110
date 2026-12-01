using System.Diagnostics;
using System.Text.Json;
using FarmMonitoring.IntegrationTests;
using FarmMonitoring.Infrastructure.Persistence;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

if (args.Length != 2) throw new ArgumentException("Expected frontend path and configuration.");
var factory = new ApiFactory { ExplicitContentRoot = Path.GetFullPath("src/FarmMonitoring.Api") };
await factory.InitializeAsync();
try
{
    var f = await Mf03Fixture.CreateAsync(factory);
    await using var scope = factory.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    var assignment = await db.RentalDeviceAssignments.SingleAsync(x => x.Id == f.AssignmentId);
    var next = new Uav { Code = "E2E-REPLACEMENT", Name = "E2E replacement UAV", IsActive = true, CreatedAt = DateTimeOffset.UtcNow };
    db.Uavs.Add(next); await db.SaveChangesAsync();
    var installation = await db.InstallationJobs.Include(x => x.InstallationRequest).ThenInclude(x => x.Proposal).SingleAsync(x => x.Id == f.InstallationJobId);
    var zone = new SurveyZone { SurveyId = installation.InstallationRequest.Proposal.SurveyId, Name = "E2E installation zone", InstallationLocation = "Field" };
    db.Add(new ProposalLine { ProposalId = installation.InstallationRequest.ProposalId, SurveyZone = zone, DeviceType = "E2E installation UAV", Quantity = 1, InstallationLocation = "Field", MonthlyRentVnd = 1000 });
    var installationUav = new Uav { Code = "E2E-INSTALLATION", Name = "Installation UAV", IsActive = true, CreatedAt = DateTimeOffset.UtcNow };
    db.Uavs.Add(installationUav); await db.SaveChangesAsync();
    var accounts = await db.Users.Where(x => new[] { f.AdminId, f.OwnerAId, f.OwnerBId, f.TechnicianAId, f.TechnicianBId }.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Email);
    var start = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
    foreach (var arg in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", Path.Combine(args[0], "scripts", "Test-Browser.ps1"), "-Configuration", args[1], "-Spec", "mf03.spec.js" }) start.ArgumentList.Add(arg);
    start.Environment["TEST_POSTGRES_CONNECTION"] = factory.ConnectionString;
    start.Environment["E2E_MF03_FIXTURE"] = JsonSerializer.Serialize(new { fixture = f, accounts, contractId = assignment.ContractId, replacementCode = next.Code, installationUavId = installationUav.Id, installationCode = installationUav.Code });
    using var process = Process.Start(start) ?? throw new Exception("Cannot start browser harness.");
    async Task Forward(StreamReader reader) {
        while (await reader.ReadLineAsync() is { } line) Console.WriteLine(line);
    }
    await Task.WhenAll(Forward(process.StandardOutput), Forward(process.StandardError), process.WaitForExitAsync());
    if (process.ExitCode != 0) throw new Exception("MF03 browser suite failed; inspect FE/test-results.");
}
finally { await factory.DisposeAsync(); }
