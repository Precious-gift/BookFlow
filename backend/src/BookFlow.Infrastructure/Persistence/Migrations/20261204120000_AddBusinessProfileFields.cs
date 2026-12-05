using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Infrastructure;
using BookFlow.Infrastructure.Persistence;

#nullable disable

namespace BookFlow.Infrastructure.Persistence.Migrations;

[DbContext(typeof(BookFlowDbContext))]
[Migration("20261204120000_AddBusinessProfileFields")]
public partial class AddBusinessProfileFields : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Bio",
            table: "Businesses",
            type: "nvarchar(2000)",
            maxLength: 2000,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "LogoUrl",
            table: "Businesses",
            type: "nvarchar(2048)",
            maxLength: 2048,
            nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "Bio",
            table: "Businesses");

        migrationBuilder.DropColumn(
            name: "LogoUrl",
            table: "Businesses");
    }
}
