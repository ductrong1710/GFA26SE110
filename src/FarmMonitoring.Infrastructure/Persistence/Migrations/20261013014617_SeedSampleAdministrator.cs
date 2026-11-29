using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations;

public partial class SeedSampleAdministrator : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Retain the migration ID for existing databases. Bootstrap now uses configured admin credentials.
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Existing accounts may own operational data and are preserved.
    }
}
