using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Mf01ScheduleEvents : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "mf01_schedule_events",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    ResourceId = table.Column<int>(type: "integer", nullable: false),
                    Revision = table.Column<int>(type: "integer", nullable: false),
                    TripId = table.Column<int>(type: "integer", nullable: true),
                    Action = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    At = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ActorId = table.Column<int>(type: "integer", nullable: true),
                    PreviousEmployeeId = table.Column<int>(type: "integer", nullable: true),
                    EmployeeId = table.Column<int>(type: "integer", nullable: false),
                    PreviousAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    AppointmentAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    Source = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    ResumeStatus = table.Column<string>(type: "character varying(48)", maxLength: 48, nullable: true),
                    ResponsibleId = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_mf01_schedule_events", x => x.Id);
                    table.CheckConstraint("ck_mf01_schedule_target", "\"Kind\" IN ('survey','installation','retrieval') AND \"ResourceId\" > 0 AND \"Revision\" >= 0");
                });

            migrationBuilder.CreateIndex(
                name: "IX_mf01_schedule_events_Kind_ResourceId_Id",
                table: "mf01_schedule_events",
                columns: new[] { "Kind", "ResourceId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_mf01_schedule_events_Kind_ResourceId_Revision_Action_Source",
                table: "mf01_schedule_events",
                columns: new[] { "Kind", "ResourceId", "Revision", "Action", "Source" },
                unique: true,
                filter: "\"Source\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "mf01_schedule_events");
        }
    }
}
