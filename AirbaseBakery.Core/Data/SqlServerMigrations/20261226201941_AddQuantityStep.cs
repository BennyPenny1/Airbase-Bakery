using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AirbaseBakery.Core.Data.SqlServerMigrations
{
    /// <inheritdoc />
    public partial class AddQuantityStep : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "QuantityStep",
                table: "Products",
                type: "int",
                nullable: false,
                defaultValue: 1);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "QuantityStep",
                table: "Products");
        }
    }
}
