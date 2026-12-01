using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace LeaveNow.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddDiscovery : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DedupeKey",
                table: "Jobs",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "DetailsFetchedAt",
                table: "Jobs",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "PostedAt",
                table: "Jobs",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RejectReason",
                table: "Jobs",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SalaryText",
                table: "Jobs",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SavedSearchId",
                table: "Jobs",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ScanSchedules",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false),
                    NextScanAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LastStartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LastFinishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ScanSchedules", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SiteStates",
                columns: table => new
                {
                    Site = table.Column<string>(type: "text", nullable: false),
                    PauseReason = table.Column<string>(type: "text", nullable: true),
                    PausedUntil = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ConsecutiveFailures = table.Column<int>(type: "integer", nullable: false),
                    LastError = table.Column<string>(type: "text", nullable: true),
                    LastScanAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    DryRunOnly = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SiteStates", x => x.Site);
                });

            migrationBuilder.InsertData(
                table: "ScanSchedules",
                columns: new[] { "Id", "LastFinishedAt", "LastStartedAt", "NextScanAt" },
                values: new object[] { 1, null, null, null });

            migrationBuilder.InsertData(
                table: "SiteStates",
                columns: new[] { "Site", "ConsecutiveFailures", "DryRunOnly", "LastError", "LastScanAt", "PauseReason", "PausedUntil" },
                values: new object[,]
                {
                    { "JobStreet", 0, true, null, null, null, null },
                    { "LinkedIn", 0, true, null, null, null, null }
                });

            migrationBuilder.CreateIndex(
                name: "IX_Jobs_DedupeKey_DiscoveredAt",
                table: "Jobs",
                columns: new[] { "DedupeKey", "DiscoveredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Jobs_DiscoveredAt",
                table: "Jobs",
                column: "DiscoveredAt");

            migrationBuilder.CreateIndex(
                name: "IX_Jobs_SavedSearchId",
                table: "Jobs",
                column: "SavedSearchId");

            migrationBuilder.AddForeignKey(
                name: "FK_Jobs_SavedSearches_SavedSearchId",
                table: "Jobs",
                column: "SavedSearchId",
                principalTable: "SavedSearches",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Jobs_SavedSearches_SavedSearchId",
                table: "Jobs");

            migrationBuilder.DropTable(
                name: "ScanSchedules");

            migrationBuilder.DropTable(
                name: "SiteStates");

            migrationBuilder.DropIndex(
                name: "IX_Jobs_DedupeKey_DiscoveredAt",
                table: "Jobs");

            migrationBuilder.DropIndex(
                name: "IX_Jobs_DiscoveredAt",
                table: "Jobs");

            migrationBuilder.DropIndex(
                name: "IX_Jobs_SavedSearchId",
                table: "Jobs");

            migrationBuilder.DropColumn(
                name: "DedupeKey",
                table: "Jobs");

            migrationBuilder.DropColumn(
                name: "DetailsFetchedAt",
                table: "Jobs");

            migrationBuilder.DropColumn(
                name: "PostedAt",
                table: "Jobs");

            migrationBuilder.DropColumn(
                name: "RejectReason",
                table: "Jobs");

            migrationBuilder.DropColumn(
                name: "SalaryText",
                table: "Jobs");

            migrationBuilder.DropColumn(
                name: "SavedSearchId",
                table: "Jobs");
        }
    }
}
