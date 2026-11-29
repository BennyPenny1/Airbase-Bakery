using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AirbaseBakery.Core.Data.SqlServerMigrations;

/// <inheritdoc />
public partial class ManualPayments : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            "ManualPayments",
            table => new
            {
                Id = table.Column<int>("int", nullable: false).Annotation("SqlServer:Identity", "1, 1"),
                Date = table.Column<DateOnly>("date", nullable: false),
                AmountCents = table.Column<long>("bigint", nullable: false),
                Method = table.Column<string>("nvarchar(40)", maxLength: 40, nullable: false),
                Customer = table.Column<string>("nvarchar(200)", maxLength: 200, nullable: true),
                Note = table.Column<string>("nvarchar(500)", maxLength: 500, nullable: true),
                CreatedAt = table.Column<DateTimeOffset>("datetimeoffset", nullable: false)
            },
            constraints: table => { table.PrimaryKey("PK_ManualPayments", x => x.Id); });

        migrationBuilder.CreateIndex("IX_ManualPayments_Date", "ManualPayments", "Date");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable("ManualPayments");
    }
}