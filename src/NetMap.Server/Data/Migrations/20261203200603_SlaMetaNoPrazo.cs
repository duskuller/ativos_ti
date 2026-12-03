using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NetMap.Server.Data.Migrations
{
    /// <inheritdoc />
    public partial class SlaMetaNoPrazo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<double>(
                name: "OnTimeTargetPercent",
                table: "SlaSettings",
                type: "double precision",
                nullable: false,
                defaultValue: 90.0); // empresas que já tinham SLA começam com a meta padrão (90%)
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "OnTimeTargetPercent",
                table: "SlaSettings");
        }
    }
}
