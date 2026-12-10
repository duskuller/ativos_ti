using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NetMap.Server.Data.Migrations
{
    /// <inheritdoc />
    public partial class AcessoRemoto : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "MeshGroupId",
                table: "Tenants",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "RemoteKeyCreatedAt",
                table: "Tenants",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RemoteKeyHash",
                table: "Tenants",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RemoteKeyPrefix",
                table: "Tenants",
                type: "text",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "RemoteNodes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    MeshNodeId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    DeviceId = table.Column<Guid>(type: "uuid", nullable: true),
                    Hostname = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Ips = table.Column<string[]>(type: "text[]", nullable: false),
                    Online = table.Column<bool>(type: "boolean", nullable: false),
                    LoggedUser = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    DesktopSessions = table.Column<int>(type: "integer", nullable: false),
                    LastSeenAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RemoteNodes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RemoteNodes_Devices_DeviceId",
                        column: x => x.DeviceId,
                        principalTable: "Devices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "RemoteSessions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    DeviceId = table.Column<Guid>(type: "uuid", nullable: true),
                    DeviceName = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    MeshNodeId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserName = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    PcUser = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    StartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    EndedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Result = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RemoteSessions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RemoteSessions_Devices_DeviceId",
                        column: x => x.DeviceId,
                        principalTable: "Devices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "RemoteSettings",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    PromptUser = table.Column<bool>(type: "boolean", nullable: false),
                    AllowFiles = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RemoteSettings", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Tenants_RemoteKeyHash",
                table: "Tenants",
                column: "RemoteKeyHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RemoteNodes_DeviceId",
                table: "RemoteNodes",
                column: "DeviceId");

            migrationBuilder.CreateIndex(
                name: "IX_RemoteNodes_TenantId_MeshNodeId",
                table: "RemoteNodes",
                columns: new[] { "TenantId", "MeshNodeId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RemoteSessions_DeviceId",
                table: "RemoteSessions",
                column: "DeviceId");

            migrationBuilder.CreateIndex(
                name: "IX_RemoteSessions_TenantId_StartedAt",
                table: "RemoteSessions",
                columns: new[] { "TenantId", "StartedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_RemoteSettings_TenantId",
                table: "RemoteSettings",
                column: "TenantId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RemoteNodes");

            migrationBuilder.DropTable(
                name: "RemoteSessions");

            migrationBuilder.DropTable(
                name: "RemoteSettings");

            migrationBuilder.DropIndex(
                name: "IX_Tenants_RemoteKeyHash",
                table: "Tenants");

            migrationBuilder.DropColumn(
                name: "MeshGroupId",
                table: "Tenants");

            migrationBuilder.DropColumn(
                name: "RemoteKeyCreatedAt",
                table: "Tenants");

            migrationBuilder.DropColumn(
                name: "RemoteKeyHash",
                table: "Tenants");

            migrationBuilder.DropColumn(
                name: "RemoteKeyPrefix",
                table: "Tenants");
        }
    }
}
