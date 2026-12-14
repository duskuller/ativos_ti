using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NetMap.Server.Data.Migrations
{
    /// <inheritdoc />
    public partial class RelatoriosUltimoLogon : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Idempotente: instalações podem pular versões ou ficar com migração pela metade.
            migrationBuilder.Sql(@"
ALTER TABLE ""RemoteNodes"" ADD COLUMN IF NOT EXISTS ""LastLoggedAt"" timestamp with time zone NULL;
ALTER TABLE ""RemoteNodes"" ADD COLUMN IF NOT EXISTS ""LastLoggedUser"" character varying(120) NULL;
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "LastLoggedAt",
                table: "RemoteNodes");

            migrationBuilder.DropColumn(
                name: "LastLoggedUser",
                table: "RemoteNodes");
        }
    }
}
