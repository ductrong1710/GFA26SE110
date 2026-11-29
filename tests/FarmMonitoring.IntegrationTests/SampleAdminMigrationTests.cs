using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Entities;
using FarmMonitoring.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace FarmMonitoring.IntegrationTests;

[Collection("PostgreSQL Auth")]
public class SampleAdminMigrationTests
{
    private const string PreviousMigration = "20261007094620_AddUserFarmAssignments";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Fresh_and_upgraded_databases_require_explicit_admin_bootstrap(bool upgrade)
    {
        await using var factory = new ApiFactory { SeedAccounts = false, InitialMigration = upgrade ? PreviousMigration : null };
        await factory.InitializeAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (upgrade) await db.GetService<IMigrator>().MigrateAsync();
        Assert.False(await db.UserRoles.AnyAsync(x => x.Role.Name == "FarmAdministrator"));
    }

    [Fact]
    public async Task Upgrade_does_not_promote_reactivate_or_reset_an_existing_email()
    {
        await using var factory = new ApiFactory { SeedAccounts = false, InitialMigration = PreviousMigration };
        await factory.InitializeAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = new User { Email = "admin@sep.local", FullName = "Existing owner", IsActive = false, CreatedAt = DateTimeOffset.UtcNow };
        user.PasswordHash = scope.ServiceProvider.GetRequiredService<IPasswordService>().Hash(user, "Existing-password-123!");
        // Insert only the columns that existed before the migration under test.
        await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO users (email, full_name, password_hash, is_active, created_at) VALUES ({user.Email}, {user.FullName}, {user.PasswordHash}, {user.IsActive}, {user.CreatedAt})");
        await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO user_roles (user_id, role_id) SELECT id, 3 FROM users WHERE email = {user.Email}");
        var hash = user.PasswordHash;
        await db.GetService<IMigrator>().MigrateAsync();
        db.ChangeTracker.Clear();
        var existing = await db.Users.Include(x => x.UserRoles).ThenInclude(x => x.Role).SingleAsync(x => x.Email == user.Email);
        Assert.False(existing.IsActive);
        Assert.Equal(hash, existing.PasswordHash);
        Assert.Equal("Existing owner", existing.FullName);
        Assert.Equal("FarmOwner", Assert.Single(existing.UserRoles).Role.Name);
    }
}
