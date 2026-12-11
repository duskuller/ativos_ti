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
            // Coletor de atualizacoes.
            // "IF NOT EXISTS": a 1a instalacao real (1.1.2 -> 1.1.7) achou parte disto ja criada e o servidor
            // nao subia (500.30). Mesmo resultado final; so nao quebra quando algo ja existe.
            migrationBuilder.Sql(@"
ALTER TABLE ""Tenants"" ADD COLUMN IF NOT EXISTS ""CollectorKeyCreatedAt"" timestamp with time zone;

ALTER TABLE ""Tenants"" ADD COLUMN IF NOT EXISTS ""CollectorKeyHash"" text;

ALTER TABLE ""Tenants"" ADD COLUMN IF NOT EXISTS ""CollectorKeyPrefix"" text;

CREATE TABLE IF NOT EXISTS ""MachineInventories"" (
    ""Id"" uuid NOT NULL,
    ""TenantId"" uuid NOT NULL,
    ""DeviceId"" uuid,
    ""Hostname"" character varying(64) NOT NULL,
    ""Domain"" character varying(128),
    ""Ips"" text[] NOT NULL,
    ""OsLabel"" character varying(120),
    ""OsBuild"" character varying(40),
    ""PendingCount"" integer NOT NULL,
    ""SecurityCount"" integer NOT NULL,
    ""AppCount"" integer NOT NULL,
    ""AppsAvailable"" boolean NOT NULL,
    ""RebootPending"" boolean NOT NULL,
    ""HasErrors"" boolean NOT NULL,
    ""CollectorVersion"" character varying(20),
    ""CollectedAt"" timestamp with time zone NOT NULL,
    ""DataJson"" jsonb NOT NULL,
    CONSTRAINT ""PK_MachineInventories"" PRIMARY KEY (""Id""),
    CONSTRAINT ""FK_MachineInventories_Devices_DeviceId"" FOREIGN KEY (""DeviceId"") REFERENCES ""Devices"" (""Id"") ON DELETE SET NULL
);

CREATE UNIQUE INDEX IF NOT EXISTS ""IX_Tenants_CollectorKeyHash"" ON ""Tenants"" (""CollectorKeyHash"");

CREATE INDEX IF NOT EXISTS ""IX_MachineInventories_DeviceId"" ON ""MachineInventories"" (""DeviceId"");

CREATE UNIQUE INDEX IF NOT EXISTS ""IX_MachineInventories_TenantId_Hostname"" ON ""MachineInventories"" (""TenantId"", ""Hostname"");
");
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
