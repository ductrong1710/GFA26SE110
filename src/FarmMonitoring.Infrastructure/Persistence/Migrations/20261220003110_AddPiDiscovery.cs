using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPiDiscovery : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "pi_discoveries",
                columns: table => new
                {
                    Fingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Challenge = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    ChallengeUntil = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    BoardSerial = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    Model = table.Column<string>(type: "character varying(96)", maxLength: 96, nullable: true),
                    ProofHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    CanBlink = table.Column<bool>(type: "boolean", nullable: false),
                    SeenAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    VerificationId = table.Column<Guid>(type: "uuid", nullable: true),
                    VerifiedBy = table.Column<int>(type: "integer", nullable: true),
                    TargetId = table.Column<int>(type: "integer", nullable: true),
                    Pattern = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: true),
                    VerifyUntil = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Shown = table.Column<bool>(type: "boolean", nullable: false),
                    PairingId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_pi_discoveries", x => x.Fingerprint);
                    table.ForeignKey(
                        name: "FK_pi_discoveries_gateway_pairings_PairingId",
                        column: x => x.PairingId,
                        principalTable: "gateway_pairings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_pi_discoveries_PairingId",
                table: "pi_discoveries",
                column: "PairingId");

            migrationBuilder.CreateIndex(
                name: "IX_pi_discoveries_SeenAt",
                table: "pi_discoveries",
                column: "SeenAt");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "pi_discoveries");
        }
    }
}
