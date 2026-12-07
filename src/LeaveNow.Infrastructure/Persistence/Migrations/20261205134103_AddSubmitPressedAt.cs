using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LeaveNow.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSubmitPressedAt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "SubmitPressedAt",
                table: "ApplicationAttempts",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SubmitPressedAt",
                table: "ApplicationAttempts");
        }
    }
}
