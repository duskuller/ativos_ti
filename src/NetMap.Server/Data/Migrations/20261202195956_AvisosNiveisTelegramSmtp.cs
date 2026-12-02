using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NetMap.Server.Data.Migrations
{
    /// <inheritdoc />
    public partial class AvisosNiveisTelegramSmtp : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "SmtpFrom",
                table: "Tenants",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SmtpHost",
                table: "Tenants",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SmtpPasswordProtected",
                table: "Tenants",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SmtpPort",
                table: "Tenants",
                type: "integer",
                nullable: false,
                defaultValue: 587);

            migrationBuilder.AddColumn<bool>(
                name: "SmtpUseStartTls",
                table: "Tenants",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<string>(
                name: "SmtpUser",
                table: "Tenants",
                type: "text",
                nullable: true);

            // Canais que já existiam continuam recebendo avisos críticos e de normalização.
            migrationBuilder.AddColumn<string[]>(
                name: "Levels",
                table: "Channels",
                type: "text[]",
                nullable: false,
                defaultValue: new[] { "Critical" });

            migrationBuilder.AddColumn<bool>(
                name: "NotifyRecovery",
                table: "Channels",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<string>(
                name: "SecretProtected",
                table: "Channels",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SmtpFrom",
                table: "Tenants");

            migrationBuilder.DropColumn(
                name: "SmtpHost",
                table: "Tenants");

            migrationBuilder.DropColumn(
                name: "SmtpPasswordProtected",
                table: "Tenants");

            migrationBuilder.DropColumn(
                name: "SmtpPort",
                table: "Tenants");

            migrationBuilder.DropColumn(
                name: "SmtpUseStartTls",
                table: "Tenants");

            migrationBuilder.DropColumn(
                name: "SmtpUser",
                table: "Tenants");

            migrationBuilder.DropColumn(
                name: "Levels",
                table: "Channels");

            migrationBuilder.DropColumn(
                name: "NotifyRecovery",
                table: "Channels");

            migrationBuilder.DropColumn(
                name: "SecretProtected",
                table: "Channels");
        }
    }
}
