using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace JiraTaskTracker.Infrastructure.Data.Migrations
{
    [Microsoft.EntityFrameworkCore.Infrastructure.DbContext(typeof(JiraTaskTracker.Infrastructure.Data.AppDbContext))]
    [Migration("20260329100000_AddIsNew")]
    public partial class AddIsNew : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsNew",
                table: "Tasks",
                type: "bit",
                nullable: false,
                defaultValue: false);  // default existing rows to false
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "IsNew", table: "Tasks");
        }
    }
}
