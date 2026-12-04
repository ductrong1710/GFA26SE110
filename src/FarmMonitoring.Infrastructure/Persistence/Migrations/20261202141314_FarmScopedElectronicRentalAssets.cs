using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace FarmMonitoring.Infrastructure.Persistence.Migrations;

public partial class FarmScopedElectronicRentalAssets : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "electronic_rental_farm_serials",
            columns: table => new
            {
                Id = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                ElectronicRentalId = table.Column<int>(type: "integer", nullable: false),
                SetupId = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_electronic_rental_farm_serials", x => x.Id);
                table.ForeignKey("FK_electronic_rental_farm_serials_electronic_rentals_ElectronicRentalId",
                    x => x.ElectronicRentalId, "electronic_rentals", "id", onDelete: ReferentialAction.Restrict);
                table.ForeignKey("FK_electronic_rental_farm_serials_installation_device_setups_SetupId",
                    x => x.SetupId, "installation_device_setups", "Id", onDelete: ReferentialAction.Restrict);
            });
        migrationBuilder.CreateIndex("IX_electronic_rental_farm_serials_ElectronicRentalId",
            "electronic_rental_farm_serials", "ElectronicRentalId");
        migrationBuilder.CreateIndex("IX_electronic_rental_farm_serials_SetupId",
            "electronic_rental_farm_serials", "SetupId", unique: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropTable("electronic_rental_farm_serials");
}
