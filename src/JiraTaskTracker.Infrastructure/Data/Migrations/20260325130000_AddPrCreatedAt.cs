using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace JiraTaskTracker.Infrastructure.Data.Migrations
{
    [Microsoft.EntityFrameworkCore.Infrastructure.DbContext(typeof(JiraTaskTracker.Infrastructure.Data.AppDbContext))]
    [Migration("20260325130000_AddPrCreatedAt")]
    public partial class AddPrCreatedAt : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "PrCreatedAt",
                table: "TaskPrLinks",
                type: "datetime2",
                nullable: true);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "PrCreatedAt", table: "TaskPrLinks");
        }
    }
}
