using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NetMap.Server.Data.Migrations
{
    /// <inheritdoc />
    public partial class OperadorasMultiLink : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CircuitId",
                table: "SlaIncidents",
                type: "character varying(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "LinkProviderId",
                table: "SlaIncidents",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "LinkRole",
                table: "SlaIncidents",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "BandwidthMbps",
                table: "Devices",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CircuitId",
                table: "Devices",
                type: "character varying(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsLink",
                table: "Devices",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "LinkProviderId",
                table: "Devices",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "LinkRole",
                table: "Devices",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "LinkProviders",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    SupportPhone = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    SupportEmail = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    ContractNumber = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    ContractRepairHours = table.Column<double>(type: "double precision", nullable: true),
                    Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LinkProviders", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Devices_LinkProviderId",
                table: "Devices",
                column: "LinkProviderId");

            migrationBuilder.CreateIndex(
                name: "IX_LinkProviders_TenantId_Name",
                table: "LinkProviders",
                columns: new[] { "TenantId", "Name" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Devices_LinkProviders_LinkProviderId",
                table: "Devices",
                column: "LinkProviderId",
                principalTable: "LinkProviders",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            // Conversão dos dados: a antiga "porta de entrada" vira link da filial (só se o equipamento é da própria
            // filial; antes, um gateway apontando para equipamento de outra filial já era ignorado).
            migrationBuilder.Sql("""
                UPDATE "Devices" SET "IsLink" = true
                FROM "Sites"
                WHERE "Sites"."GatewayDeviceId" = "Devices"."Id" AND "Sites"."Id" = "Devices"."SiteId";
                """);

            // Uma operadora por nome distinto (sem diferenciar maiúsculas/espaços nas pontas) por empresa, com a
            // grafia aparada da primeira filial em ordem de nome. Filiais sem porta de entrada também contam.
            migrationBuilder.Sql("""
                INSERT INTO "LinkProviders" ("Id", "TenantId", "Name", "CreatedAt")
                SELECT gen_random_uuid(), x."TenantId", x."Name", now()
                FROM (
                    SELECT DISTINCT ON ("TenantId", lower(btrim("LinkProvider")))
                        "TenantId", btrim("LinkProvider") AS "Name"
                    FROM "Sites"
                    WHERE "LinkProvider" IS NOT NULL AND btrim("LinkProvider") <> ''
                    ORDER BY "TenantId", lower(btrim("LinkProvider")), "Name", "Id"
                ) x;
                """);

            // Liga cada link convertido à operadora da sua filial (mesma empresa, nome normalizado).
            migrationBuilder.Sql("""
                UPDATE "Devices" SET "LinkProviderId" = p."Id"
                FROM "Sites" s
                JOIN "LinkProviders" p ON p."TenantId" = s."TenantId"
                    AND lower(p."Name") = lower(btrim(s."LinkProvider"))
                WHERE s."GatewayDeviceId" = "Devices"."Id" AND s."Id" = "Devices"."SiteId"
                    AND "Devices"."TenantId" = s."TenantId";
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Devices_LinkProviders_LinkProviderId",
                table: "Devices");

            migrationBuilder.DropTable(
                name: "LinkProviders");

            migrationBuilder.DropIndex(
                name: "IX_Devices_LinkProviderId",
                table: "Devices");

            migrationBuilder.DropColumn(
                name: "CircuitId",
                table: "SlaIncidents");

            migrationBuilder.DropColumn(
                name: "LinkProviderId",
                table: "SlaIncidents");

            migrationBuilder.DropColumn(
                name: "LinkRole",
                table: "SlaIncidents");

            migrationBuilder.DropColumn(
                name: "BandwidthMbps",
                table: "Devices");

            migrationBuilder.DropColumn(
                name: "CircuitId",
                table: "Devices");

            migrationBuilder.DropColumn(
                name: "IsLink",
                table: "Devices");

            migrationBuilder.DropColumn(
                name: "LinkProviderId",
                table: "Devices");

            migrationBuilder.DropColumn(
                name: "LinkRole",
                table: "Devices");
        }
    }
}
