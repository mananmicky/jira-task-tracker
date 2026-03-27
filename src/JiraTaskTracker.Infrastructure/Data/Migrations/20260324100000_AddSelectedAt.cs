using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace JiraTaskTracker.Infrastructure.Data.Migrations
{
    [DbContext(typeof(JiraTaskTracker.Infrastructure.Data.AppDbContext))]
    [Migration("20260324100000_AddSelectedAt")]
    public partial class AddSelectedAt : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "SelectedAt",
                table: "Tasks",
                type: "datetime2",
                nullable: true);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "SelectedAt", table: "Tasks");
        }
    }
}
