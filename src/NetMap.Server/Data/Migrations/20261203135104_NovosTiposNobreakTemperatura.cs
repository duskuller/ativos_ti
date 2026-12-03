using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NetMap.Server.Data.Migrations
{
    /// <inheritdoc />
    public partial class NovosTiposNobreakTemperatura : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<double>(
                name: "SensorDivisor",
                table: "Devices",
                type: "double precision",
                nullable: false,
                defaultValue: 1.0);

            migrationBuilder.AddColumn<string>(
                name: "SensorOid",
                table: "Devices",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "TempCriticalAbove",
                table: "Devices",
                type: "double precision",
                nullable: false,
                defaultValue: 40.0);

            migrationBuilder.AddColumn<double>(
                name: "TempWarnAbove",
                table: "Devices",
                type: "double precision",
                nullable: false,
                defaultValue: 32.0);

            migrationBuilder.AddColumn<int>(
                name: "UpsWarnBelowPercent",
                table: "Devices",
                type: "integer",
                nullable: false,
                defaultValue: 30);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SensorDivisor",
                table: "Devices");

            migrationBuilder.DropColumn(
                name: "SensorOid",
                table: "Devices");

            migrationBuilder.DropColumn(
                name: "TempCriticalAbove",
                table: "Devices");

            migrationBuilder.DropColumn(
                name: "TempWarnAbove",
                table: "Devices");

            migrationBuilder.DropColumn(
                name: "UpsWarnBelowPercent",
                table: "Devices");
        }
    }
}
