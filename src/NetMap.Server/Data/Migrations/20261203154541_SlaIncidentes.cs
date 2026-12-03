using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace NetMap.Server.Data.Migrations
{
    /// <inheritdoc />
    public partial class SlaIncidentes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "LinkProvider",
                table: "Sites",
                type: "character varying(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "MonitoringGaps",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    StartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    EndedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MonitoringGaps", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SlaIncidents",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    DeviceId = table.Column<Guid>(type: "uuid", nullable: false),
                    SiteId = table.Column<Guid>(type: "uuid", nullable: false),
                    Level = table.Column<int>(type: "integer", nullable: false),
                    Cause = table.Column<int>(type: "integer", nullable: false),
                    StartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    EndedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    TargetMinutes = table.Column<int>(type: "integer", nullable: false),
                    EscalatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    EscalatedTargetMinutes = table.Column<int>(type: "integer", nullable: true),
                    Calendar = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    State = table.Column<int>(type: "integer", nullable: false),
                    DeviceName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SlaIncidents", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SlaSettings",
                columns: table => new
                {
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    CriticalMinutes = table.Column<int>(type: "integer", nullable: false),
                    HighMinutes = table.Column<int>(type: "integer", nullable: false),
                    WarningMinutes = table.Column<int>(type: "integer", nullable: false),
                    BusinessHoursOnly = table.Column<bool>(type: "boolean", nullable: false),
                    BusinessStart = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    BusinessEnd = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    BusinessDays = table.Column<int[]>(type: "integer[]", nullable: false),
                    TimeZoneId = table.Column<string>(type: "text", nullable: false),
                    AvailabilityTargetPercent = table.Column<double>(type: "double precision", nullable: false),
                    ReportEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    ReportRecipients = table.Column<string>(type: "text", nullable: true),
                    LastReportMonth = table.Column<string>(type: "text", nullable: true),
                    ShowOnTv = table.Column<bool>(type: "boolean", nullable: false),
                    MeasuredSince = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SlaSettings", x => x.TenantId);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MonitoringGaps_TenantId_StartedAt",
                table: "MonitoringGaps",
                columns: new[] { "TenantId", "StartedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_SlaIncidents_TenantId_DeviceId_State",
                table: "SlaIncidents",
                columns: new[] { "TenantId", "DeviceId", "State" });

            migrationBuilder.CreateIndex(
                name: "IX_SlaIncidents_TenantId_StartedAt",
                table: "SlaIncidents",
                columns: new[] { "TenantId", "StartedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MonitoringGaps");

            migrationBuilder.DropTable(
                name: "SlaIncidents");

            migrationBuilder.DropTable(
                name: "SlaSettings");

            migrationBuilder.DropColumn(
                name: "LinkProvider",
                table: "Sites");
        }
    }
}
