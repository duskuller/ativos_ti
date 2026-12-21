using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NetMap.Server.Data.Migrations
{
    /// <inheritdoc />
    public partial class ManutencaoGarantia : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Idempotente (instalações reais já pularam versões e ficaram com migração pela metade).
            migrationBuilder.Sql("""
                ALTER TABLE "Devices" ADD COLUMN IF NOT EXISTS "SerialNumber" character varying(60) NULL;
                ALTER TABLE "Devices" ADD COLUMN IF NOT EXISTS "WarrantyUntil" date NULL;
                ALTER TABLE "Devices" ADD COLUMN IF NOT EXISTS "WarrantyAlertStage" integer NULL;

                CREATE TABLE IF NOT EXISTS "MaintenanceWindows" (
                    "Id" uuid NOT NULL,
                    "TenantId" uuid NOT NULL,
                    "SiteId" uuid NULL,
                    "DeviceId" uuid NULL,
                    "StartsAt" timestamp with time zone NOT NULL,
                    "EndsAt" timestamp with time zone NOT NULL,
                    "Reason" character varying(200) NOT NULL,
                    "CreatedBy" character varying(120) NULL,
                    "CreatedAt" timestamp with time zone NOT NULL,
                    "EndProcessed" boolean NOT NULL DEFAULT FALSE,
                    CONSTRAINT "PK_MaintenanceWindows" PRIMARY KEY ("Id"),
                    CONSTRAINT "FK_MaintenanceWindows_Devices_DeviceId" FOREIGN KEY ("DeviceId") REFERENCES "Devices" ("Id") ON DELETE CASCADE,
                    CONSTRAINT "FK_MaintenanceWindows_Sites_SiteId" FOREIGN KEY ("SiteId") REFERENCES "Sites" ("Id") ON DELETE CASCADE
                );
                CREATE INDEX IF NOT EXISTS "IX_MaintenanceWindows_DeviceId" ON "MaintenanceWindows" ("DeviceId");
                CREATE INDEX IF NOT EXISTS "IX_MaintenanceWindows_SiteId" ON "MaintenanceWindows" ("SiteId");
                CREATE INDEX IF NOT EXISTS "IX_MaintenanceWindows_TenantId_EndsAt" ON "MaintenanceWindows" ("TenantId", "EndsAt");

                CREATE TABLE IF NOT EXISTS "SoftwareLicenses" (
                    "Id" uuid NOT NULL,
                    "TenantId" uuid NOT NULL,
                    "Name" character varying(120) NOT NULL,
                    "Vendor" character varying(80) NULL,
                    "Quantity" integer NULL,
                    "ExpiresAt" date NOT NULL,
                    "Notes" character varying(500) NULL,
                    "AlertStage" integer NULL,
                    "CreatedAt" timestamp with time zone NOT NULL,
                    CONSTRAINT "PK_SoftwareLicenses" PRIMARY KEY ("Id")
                );
                CREATE INDEX IF NOT EXISTS "IX_SoftwareLicenses_TenantId_ExpiresAt" ON "SoftwareLicenses" ("TenantId", "ExpiresAt");
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MaintenanceWindows");

            migrationBuilder.DropTable(
                name: "SoftwareLicenses");

            migrationBuilder.DropColumn(
                name: "SerialNumber",
                table: "Devices");

            migrationBuilder.DropColumn(
                name: "WarrantyAlertStage",
                table: "Devices");

            migrationBuilder.DropColumn(
                name: "WarrantyUntil",
                table: "Devices");
        }
    }
}
