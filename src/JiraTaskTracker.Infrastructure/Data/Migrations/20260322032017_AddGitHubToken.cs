using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace JiraTaskTracker.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddGitHubToken : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "GitHubToken",
                table: "Users",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: false,
                defaultValue: "");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "GitHubToken",
                table: "Users");
        }
    }
}
