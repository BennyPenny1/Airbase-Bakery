using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AirbaseBakery.Core.Data.SqlServerMigrations;

/// <inheritdoc />
public partial class ScheduledSalePricing : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateOnly>("SaleEndDate", "Products", "date", nullable: true);

        migrationBuilder.AddColumn<int>("SalePriceCents", "Products", "int", nullable: true);

        migrationBuilder.AddColumn<DateOnly>("SaleStartDate", "Products", "date", nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn("SaleEndDate", "Products");

        migrationBuilder.DropColumn("SalePriceCents", "Products");

        migrationBuilder.DropColumn("SaleStartDate", "Products");
    }
}