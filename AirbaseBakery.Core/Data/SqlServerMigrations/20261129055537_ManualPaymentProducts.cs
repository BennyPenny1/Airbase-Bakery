using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AirbaseBakery.Core.Data.SqlServerMigrations;

/// <inheritdoc />
public partial class ManualPaymentProducts : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn("Method", "ManualPayments");

        migrationBuilder.AddColumn<int>("ProductId", "ManualPayments", "int", nullable: true);

        migrationBuilder.AddColumn<string>(
            "ProductName",
            "ManualPayments",
            "nvarchar(200)",
            maxLength: 200,
            nullable: false,
            defaultValue: "Custom order"); // payments recorded before this change

        migrationBuilder.AddColumn<int>("Quantity", "ManualPayments", "int", nullable: false, defaultValue: 1);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn("ProductId", "ManualPayments");

        migrationBuilder.DropColumn("ProductName", "ManualPayments");

        migrationBuilder.DropColumn("Quantity", "ManualPayments");

        migrationBuilder.AddColumn<string>(
            "Method",
            "ManualPayments",
            "nvarchar(40)",
            maxLength: 40,
            nullable: false,
            defaultValue: "Custom order"); // payments recorded before this change
    }
}