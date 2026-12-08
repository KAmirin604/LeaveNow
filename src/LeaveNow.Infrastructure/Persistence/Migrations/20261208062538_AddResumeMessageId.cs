using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LeaveNow.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddResumeMessageId : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "TelegramMessageId",
                table: "TailoredResumes",
                type: "integer",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "TelegramMessageId",
                table: "TailoredResumes");
        }
    }
}
