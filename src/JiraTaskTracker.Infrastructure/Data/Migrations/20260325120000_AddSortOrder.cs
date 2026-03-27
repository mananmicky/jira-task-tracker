using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace JiraTaskTracker.Infrastructure.Data.Migrations
{
    [Microsoft.EntityFrameworkCore.Infrastructure.DbContext(typeof(JiraTaskTracker.Infrastructure.Data.AppDbContext))]
    [Migration("20260325120000_AddSortOrder")]
    public partial class AddSortOrder : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "SortOrder",
                table: "Tasks",
                type: "int",
                nullable: true);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "SortOrder", table: "Tasks");
        }
    }
}
