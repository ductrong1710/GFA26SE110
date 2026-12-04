using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class B2231SensorReadingPurpose : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "installation_job_id",
                table: "sensor_readings",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "purpose",
                table: "sensor_readings",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_sensor_readings_installation_job_id_sensor_channel_id_measu~",
                table: "sensor_readings",
                columns: new[] { "installation_job_id", "sensor_channel_id", "measured_at" });

            migrationBuilder.CreateIndex(
                name: "IX_sensor_readings_purpose_sensor_channel_id_measured_at",
                table: "sensor_readings",
                columns: new[] { "purpose", "sensor_channel_id", "measured_at" });

            migrationBuilder.AddCheckConstraint(
                name: "ck_sensor_readings_purpose_job",
                table: "sensor_readings",
                sql: "(purpose IS NULL AND installation_job_id IS NULL) OR (purpose = 'Operational' AND installation_job_id IS NULL) OR (purpose = 'InstallationTest' AND installation_job_id IS NOT NULL)");

            migrationBuilder.AddForeignKey(
                name: "FK_sensor_readings_installation_jobs_installation_job_id",
                table: "sensor_readings",
                column: "installation_job_id",
                principalTable: "installation_jobs",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_sensor_readings_installation_jobs_installation_job_id",
                table: "sensor_readings");

            migrationBuilder.DropIndex(
                name: "IX_sensor_readings_installation_job_id_sensor_channel_id_measu~",
                table: "sensor_readings");

            migrationBuilder.DropIndex(
                name: "IX_sensor_readings_purpose_sensor_channel_id_measured_at",
                table: "sensor_readings");

            migrationBuilder.DropCheckConstraint(
                name: "ck_sensor_readings_purpose_job",
                table: "sensor_readings");

            migrationBuilder.DropColumn(
                name: "installation_job_id",
                table: "sensor_readings");

            migrationBuilder.DropColumn(
                name: "purpose",
                table: "sensor_readings");
        }
    }
}
