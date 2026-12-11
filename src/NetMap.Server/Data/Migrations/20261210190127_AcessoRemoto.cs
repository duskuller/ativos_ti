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
            // Acesso remoto.
            // "IF NOT EXISTS": a 1a instalacao real (1.1.2 -> 1.1.7) achou parte disto ja criada e o servidor
            // nao subia (500.30). Mesmo resultado final; so nao quebra quando algo ja existe.
            migrationBuilder.Sql(@"
ALTER TABLE ""Tenants"" ADD COLUMN IF NOT EXISTS ""MeshGroupId"" character varying(100);

ALTER TABLE ""Tenants"" ADD COLUMN IF NOT EXISTS ""RemoteKeyCreatedAt"" timestamp with time zone;

ALTER TABLE ""Tenants"" ADD COLUMN IF NOT EXISTS ""RemoteKeyHash"" text;

ALTER TABLE ""Tenants"" ADD COLUMN IF NOT EXISTS ""RemoteKeyPrefix"" text;

CREATE TABLE IF NOT EXISTS ""RemoteNodes"" (
    ""Id"" uuid NOT NULL,
    ""TenantId"" uuid NOT NULL,
    ""MeshNodeId"" character varying(100) NOT NULL,
    ""DeviceId"" uuid,
    ""Hostname"" character varying(64) NOT NULL,
    ""Ips"" text[] NOT NULL,
    ""Online"" boolean NOT NULL,
    ""LoggedUser"" character varying(120),
    ""DesktopSessions"" integer NOT NULL,
    ""LastSeenAt"" timestamp with time zone,
    ""UpdatedAt"" timestamp with time zone NOT NULL,
    CONSTRAINT ""PK_RemoteNodes"" PRIMARY KEY (""Id""),
    CONSTRAINT ""FK_RemoteNodes_Devices_DeviceId"" FOREIGN KEY (""DeviceId"") REFERENCES ""Devices"" (""Id"") ON DELETE SET NULL
);

CREATE TABLE IF NOT EXISTS ""RemoteSessions"" (
    ""Id"" uuid NOT NULL,
    ""TenantId"" uuid NOT NULL,
    ""DeviceId"" uuid,
    ""DeviceName"" character varying(120) NOT NULL,
    ""MeshNodeId"" character varying(100),
    ""UserId"" uuid NOT NULL,
    ""UserName"" character varying(120) NOT NULL,
    ""PcUser"" character varying(120),
    ""StartedAt"" timestamp with time zone NOT NULL,
    ""EndedAt"" timestamp with time zone,
    ""Result"" character varying(20) NOT NULL,
    CONSTRAINT ""PK_RemoteSessions"" PRIMARY KEY (""Id""),
    CONSTRAINT ""FK_RemoteSessions_Devices_DeviceId"" FOREIGN KEY (""DeviceId"") REFERENCES ""Devices"" (""Id"") ON DELETE SET NULL
);

CREATE TABLE IF NOT EXISTS ""RemoteSettings"" (
    ""Id"" uuid NOT NULL,
    ""TenantId"" uuid NOT NULL,
    ""PromptUser"" boolean NOT NULL,
    ""AllowFiles"" boolean NOT NULL,
    CONSTRAINT ""PK_RemoteSettings"" PRIMARY KEY (""Id"")
);

CREATE UNIQUE INDEX IF NOT EXISTS ""IX_Tenants_RemoteKeyHash"" ON ""Tenants"" (""RemoteKeyHash"");

CREATE INDEX IF NOT EXISTS ""IX_RemoteNodes_DeviceId"" ON ""RemoteNodes"" (""DeviceId"");

CREATE UNIQUE INDEX IF NOT EXISTS ""IX_RemoteNodes_TenantId_MeshNodeId"" ON ""RemoteNodes"" (""TenantId"", ""MeshNodeId"");

CREATE INDEX IF NOT EXISTS ""IX_RemoteSessions_DeviceId"" ON ""RemoteSessions"" (""DeviceId"");

CREATE INDEX IF NOT EXISTS ""IX_RemoteSessions_TenantId_StartedAt"" ON ""RemoteSessions"" (""TenantId"", ""StartedAt"");

CREATE UNIQUE INDEX IF NOT EXISTS ""IX_RemoteSettings_TenantId"" ON ""RemoteSettings"" (""TenantId"");
");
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
