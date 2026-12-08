using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ServiceReportSerialEvidence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "SerialReplacementJson",
                table: "service_reports",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$ BEGIN
                    IF EXISTS (SELECT 1 FROM service_reports WHERE "SerialReplacementJson" IS NOT NULL) THEN
                        RAISE EXCEPTION 'Không thể hạ schema khi đã có báo cáo thay serial dịch vụ.';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropColumn(
                name: "SerialReplacementJson",
                table: "service_reports");
        }
    }
}
