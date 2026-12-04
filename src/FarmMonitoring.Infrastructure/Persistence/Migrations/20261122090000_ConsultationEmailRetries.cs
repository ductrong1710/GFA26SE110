using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace FarmMonitoring.Infrastructure.Persistence.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261122090000_ConsultationEmailRetries")]
public sealed class ConsultationEmailRetries : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>("email_attempts", "notifications", nullable: true);
        migrationBuilder.AddColumn<DateTimeOffset>("next_email_attempt_at", "notifications", nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn("email_attempts", "notifications");
        migrationBuilder.DropColumn("next_email_attempt_at", "notifications");
    }
}
