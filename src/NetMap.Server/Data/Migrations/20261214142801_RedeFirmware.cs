using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NetMap.Server.Data.Migrations
{
    /// <inheritdoc />
    public partial class RedeFirmware : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Idempotente: instalações podem pular versões ou ficar com migração pela metade.
            migrationBuilder.Sql(@"
ALTER TABLE ""DeviceStates"" ADD COLUMN IF NOT EXISTS ""BootAt"" timestamp with time zone NULL;
ALTER TABLE ""DeviceStates"" ADD COLUMN IF NOT EXISTS ""Firmware"" character varying(120) NULL;
ALTER TABLE ""DeviceStates"" ADD COLUMN IF NOT EXISTS ""SysDescription"" character varying(300) NULL;
ALTER TABLE ""DeviceStates"" ADD COLUMN IF NOT EXISTS ""SysInfoAt"" timestamp with time zone NULL;
ALTER TABLE ""DeviceStates"" ADD COLUMN IF NOT EXISTS ""SysModel"" character varying(120) NULL;
CREATE TABLE IF NOT EXISTS ""FirmwareBaselines"" (
    ""Id"" uuid NOT NULL,
    ""TenantId"" uuid NOT NULL,
    ""Match"" character varying(120) NOT NULL,
    ""Recommended"" character varying(120) NOT NULL,
    ""Notes"" character varying(500) NULL,
    ""UpdatedAt"" timestamp with time zone NOT NULL,
    CONSTRAINT ""PK_FirmwareBaselines"" PRIMARY KEY (""Id"")
);
CREATE UNIQUE INDEX IF NOT EXISTS ""IX_FirmwareBaselines_TenantId_Match"" ON ""FirmwareBaselines"" (""TenantId"", ""Match"");
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "FirmwareBaselines");

            migrationBuilder.DropColumn(
                name: "BootAt",
                table: "DeviceStates");

            migrationBuilder.DropColumn(
                name: "Firmware",
                table: "DeviceStates");

            migrationBuilder.DropColumn(
                name: "SysDescription",
                table: "DeviceStates");

            migrationBuilder.DropColumn(
                name: "SysInfoAt",
                table: "DeviceStates");

            migrationBuilder.DropColumn(
                name: "SysModel",
                table: "DeviceStates");
        }
    }
}
