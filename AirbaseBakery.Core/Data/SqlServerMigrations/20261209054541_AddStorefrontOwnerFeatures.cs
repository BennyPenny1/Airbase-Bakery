using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AirbaseBakery.Core.Data.SqlServerMigrations
{
    /// <inheritdoc />
    public partial class AddStorefrontOwnerFeatures : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "MaxOrdersPerDay",
                table: "StoreSettings",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "OrdersPaused",
                table: "StoreSettings",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "OrdersPausedMessage",
                table: "StoreSettings",
                type: "nvarchar(400)",
                maxLength: 400,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AnnouncementBar",
                table: "SiteCopy",
                type: "nvarchar(240)",
                maxLength: 240,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PickupInstructions",
                table: "SiteCopy",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Allergens",
                table: "Products",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Ingredients",
                table: "Products",
                type: "nvarchar(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ServingSize",
                table: "Products",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "MaxOrdersPerDay",
                table: "StoreSettings");

            migrationBuilder.DropColumn(
                name: "OrdersPaused",
                table: "StoreSettings");

            migrationBuilder.DropColumn(
                name: "OrdersPausedMessage",
                table: "StoreSettings");

            migrationBuilder.DropColumn(
                name: "AnnouncementBar",
                table: "SiteCopy");

            migrationBuilder.DropColumn(
                name: "PickupInstructions",
                table: "SiteCopy");

            migrationBuilder.DropColumn(
                name: "Allergens",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "Ingredients",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "ServingSize",
                table: "Products");
        }
    }
}
