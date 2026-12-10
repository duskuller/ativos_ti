using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NetMap.Server.Data.Migrations
{
    /// <inheritdoc />
    public partial class ColetorAtualizacoes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CollectorKeyCreatedAt",
                table: "Tenants",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CollectorKeyHash",
                table: "Tenants",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CollectorKeyPrefix",
                table: "Tenants",
                type: "text",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "MachineInventories",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    DeviceId = table.Column<Guid>(type: "uuid", nullable: true),
                    Hostname = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Domain = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    Ips = table.Column<string[]>(type: "text[]", nullable: false),
                    OsLabel = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    OsBuild = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    PendingCount = table.Column<int>(type: "integer", nullable: false),
                    SecurityCount = table.Column<int>(type: "integer", nullable: false),
                    AppCount = table.Column<int>(type: "integer", nullable: false),
                    AppsAvailable = table.Column<bool>(type: "boolean", nullable: false),
                    RebootPending = table.Column<bool>(type: "boolean", nullable: false),
                    HasErrors = table.Column<bool>(type: "boolean", nullable: false),
                    CollectorVersion = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    CollectedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    DataJson = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MachineInventories", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MachineInventories_Devices_DeviceId",
                        column: x => x.DeviceId,
                        principalTable: "Devices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Tenants_CollectorKeyHash",
                table: "Tenants",
                column: "CollectorKeyHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MachineInventories_DeviceId",
                table: "MachineInventories",
                column: "DeviceId");

            migrationBuilder.CreateIndex(
                name: "IX_MachineInventories_TenantId_Hostname",
                table: "MachineInventories",
                columns: new[] { "TenantId", "Hostname" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MachineInventories");

            migrationBuilder.DropIndex(
                name: "IX_Tenants_CollectorKeyHash",
                table: "Tenants");

            migrationBuilder.DropColumn(
                name: "CollectorKeyCreatedAt",
                table: "Tenants");

            migrationBuilder.DropColumn(
                name: "CollectorKeyHash",
                table: "Tenants");

            migrationBuilder.DropColumn(
                name: "CollectorKeyPrefix",
                table: "Tenants");
        }
    }
}
