using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace LeaveNow.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddApplying : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "RetryTo",
                table: "Jobs",
                type: "text",
                nullable: true);

            // Only tailoring could fail before applying existed, so every failed job so far retries from Approved.
            migrationBuilder.Sql("""UPDATE "Jobs" SET "RetryTo" = 'Approved' WHERE "Status" = 'Failed'""");

            migrationBuilder.CreateTable(
                name: "ApplicationAttempts",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    JobPostingId = table.Column<int>(type: "integer", nullable: false),
                    StartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    FinishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Outcome = table.Column<string>(type: "text", nullable: true),
                    Error = table.Column<string>(type: "text", nullable: true),
                    ScreenshotPath = table.Column<string>(type: "text", nullable: true),
                    DryRun = table.Column<bool>(type: "boolean", nullable: false),
                    NextApplyAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    NotifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApplicationAttempts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ApplicationAttempts_Jobs_JobPostingId",
                        column: x => x.JobPostingId,
                        principalTable: "Jobs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PendingQuestions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    JobPostingId = table.Column<int>(type: "integer", nullable: false),
                    Question = table.Column<string>(type: "text", nullable: false),
                    Kind = table.Column<string>(type: "text", nullable: false),
                    Options = table.Column<List<string>>(type: "text[]", nullable: false),
                    TelegramMessageId = table.Column<int>(type: "integer", nullable: true),
                    Answer = table.Column<string>(type: "text", nullable: true),
                    AskedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    AnsweredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PendingQuestions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PendingQuestions_Jobs_JobPostingId",
                        column: x => x.JobPostingId,
                        principalTable: "Jobs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationAttempts_JobPostingId_StartedAt",
                table: "ApplicationAttempts",
                columns: new[] { "JobPostingId", "StartedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationAttempts_StartedAt",
                table: "ApplicationAttempts",
                column: "StartedAt");

            migrationBuilder.CreateIndex(
                name: "IX_PendingQuestions_JobPostingId",
                table: "PendingQuestions",
                column: "JobPostingId");

            migrationBuilder.CreateIndex(
                name: "IX_PendingQuestions_TelegramMessageId",
                table: "PendingQuestions",
                column: "TelegramMessageId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ApplicationAttempts");

            migrationBuilder.DropTable(
                name: "PendingQuestions");

            migrationBuilder.DropColumn(
                name: "RetryTo",
                table: "Jobs");
        }
    }
}
