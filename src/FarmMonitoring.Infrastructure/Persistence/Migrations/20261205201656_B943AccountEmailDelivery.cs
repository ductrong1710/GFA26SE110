using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class B943AccountEmailDelivery : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "email_kind",
                table: "notifications",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE notifications
                SET status = 'FAILED', next_email_attempt_at = NULL,
                    error_message = 'Account email delivery was interrupted by a database rollback.'
                WHERE email_kind IS NOT NULL AND status IN ('PENDING', 'SENDING');
                """);
            migrationBuilder.DropColumn(
                name: "email_kind",
                table: "notifications");
        }
    }
}
