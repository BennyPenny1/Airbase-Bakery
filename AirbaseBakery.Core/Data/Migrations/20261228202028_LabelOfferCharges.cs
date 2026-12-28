using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AirbaseBakery.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class LabelOfferCharges : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "GoodForDays",
                table: "LoyaltyRewards");

            migrationBuilder.DropColumn(
                name: "IsActive",
                table: "LoyaltyRewards");

            migrationBuilder.DropColumn(
                name: "MaxPerCustomer",
                table: "LoyaltyRewards");

            migrationBuilder.AddColumn<string>(
                name: "Charge",
                table: "OrderItems",
                type: "TEXT",
                maxLength: 20,
                nullable: true);

            // Until now a charge was only known by how its name starts.
            foreach ((string charge, string start) in new[] { ("RewardMoved", "Free bake is now "), ("RewardBack", "Reward taken off: "), ("PromoBack", "Promo taken off: ") })
            {
                migrationBuilder.Sql($"UPDATE OrderItems SET Charge = '{charge}' WHERE IsFee = 1 AND ProductId IS NULL AND ProductName LIKE '{start}%'");
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Charge",
                table: "OrderItems");

            migrationBuilder.AddColumn<int>(
                name: "GoodForDays",
                table: "LoyaltyRewards",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsActive",
                table: "LoyaltyRewards",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "MaxPerCustomer",
                table: "LoyaltyRewards",
                type: "INTEGER",
                nullable: true);
        }
    }
}
