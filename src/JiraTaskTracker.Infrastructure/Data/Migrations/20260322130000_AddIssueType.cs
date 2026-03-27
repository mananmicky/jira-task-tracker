using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace JiraTaskTracker.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddIssueType : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "IssueType",
                table: "Tasks",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: false,
                defaultValue: "");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "IssueType", table: "Tasks");
        }
    }
}
