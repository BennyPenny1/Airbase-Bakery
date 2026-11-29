using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AirbaseBakery.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class ManualPaymentProducts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Method",
                table: "ManualPayments");

            migrationBuilder.AddColumn<int>(
                name: "ProductId",
                table: "ManualPayments",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProductName",
                table: "ManualPayments",
                type: "TEXT",
                maxLength: 200,
                nullable: false,
                defaultValue: "Custom order"); // payments recorded before this change

            migrationBuilder.AddColumn<int>(
                name: "Quantity",
                table: "ManualPayments",
                type: "INTEGER",
                nullable: false,
                defaultValue: 1);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ProductId",
                table: "ManualPayments");

            migrationBuilder.DropColumn(
                name: "ProductName",
                table: "ManualPayments");

            migrationBuilder.DropColumn(
                name: "Quantity",
                table: "ManualPayments");

            migrationBuilder.AddColumn<string>(
                name: "Method",
                table: "ManualPayments",
                type: "TEXT",
                maxLength: 40,
                nullable: false,
                defaultValue: "Custom order"); // payments recorded before this change
        }
    }
}
