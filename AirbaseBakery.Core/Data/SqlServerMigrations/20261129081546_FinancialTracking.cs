using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AirbaseBakery.Core.Data.SqlServerMigrations;

/// <inheritdoc />
public partial class FinancialTracking : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>("UnitCostCents", "Products", "int", nullable: true);

        migrationBuilder.AddColumn<int>("UnitCostCents", "OrderItems", "int", nullable: true);

        migrationBuilder.AddColumn<int>("UnitCostCents", "ManualPayments", "int", nullable: true);

        migrationBuilder.CreateTable(
            "Purchases",
            table => new
            {
                Id = table.Column<int>("int", nullable: false).Annotation("SqlServer:Identity", "1, 1"),
                Date = table.Column<DateOnly>("date", nullable: false),
                AmountCents = table.Column<long>("bigint", nullable: false),
                Description = table.Column<string>("nvarchar(200)", maxLength: 200, nullable: false),
                IncludedInBakeCosts = table.Column<bool>("bit", nullable: false)
            },
            constraints: table => { table.PrimaryKey("PK_Purchases", x => x.Id); });

        migrationBuilder.CreateIndex("IX_Purchases_Date", "Purchases", "Date");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable("Purchases");

        migrationBuilder.DropColumn("UnitCostCents", "Products");

        migrationBuilder.DropColumn("UnitCostCents", "OrderItems");

        migrationBuilder.DropColumn("UnitCostCents", "ManualPayments");
    }
}