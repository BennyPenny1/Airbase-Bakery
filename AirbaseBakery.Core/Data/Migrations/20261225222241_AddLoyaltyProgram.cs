using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AirbaseBakery.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddLoyaltyProgram : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "RewardId",
                table: "PromoCodes",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RewardPoints",
                table: "PromoCodes",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsReward",
                table: "Orders",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "LoyaltyEntries",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    UserId = table.Column<string>(type: "TEXT", maxLength: 450, nullable: false),
                    Points = table.Column<int>(type: "INTEGER", nullable: false),
                    Key = table.Column<string>(type: "TEXT", maxLength: 120, nullable: true),
                    OrderId = table.Column<int>(type: "INTEGER", nullable: true),
                    Rate = table.Column<int>(type: "INTEGER", nullable: true),
                    Note = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    At = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    SpendableOn = table.Column<DateOnly>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoyaltyEntries", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "LoyaltyPrograms",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    IsOn = table.Column<bool>(type: "INTEGER", nullable: false),
                    StartedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    Name = table.Column<string>(type: "TEXT", maxLength: 60, nullable: false),
                    PointName = table.Column<string>(type: "TEXT", maxLength: 30, nullable: false),
                    PointsName = table.Column<string>(type: "TEXT", maxLength: 30, nullable: false),
                    PointsPerDollar = table.Column<int>(type: "INTEGER", nullable: false),
                    FirstOrderPoints = table.Column<int>(type: "INTEGER", nullable: false),
                    ExpireAfterMonths = table.Column<int>(type: "INTEGER", nullable: true),
                    CountCustomOrders = table.Column<bool>(type: "INTEGER", nullable: false),
                    GiveBackPercent = table.Column<decimal>(type: "TEXT", precision: 5, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoyaltyPrograms", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "LoyaltyRewards",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Points = table.Column<int>(type: "INTEGER", nullable: false),
                    IsActive = table.Column<bool>(type: "INTEGER", nullable: false),
                    GoodForDays = table.Column<int>(type: "INTEGER", nullable: true),
                    MaxPerCustomer = table.Column<int>(type: "INTEGER", nullable: true),
                    Title = table.Column<string>(type: "TEXT", maxLength: 80, nullable: true),
                    PercentOff = table.Column<int>(type: "INTEGER", nullable: true),
                    AmountOffCents = table.Column<int>(type: "INTEGER", nullable: true),
                    MinimumCents = table.Column<int>(type: "INTEGER", nullable: true),
                    BakeIds = table.Column<string>(type: "TEXT", nullable: false),
                    BuyQuantity = table.Column<int>(type: "INTEGER", nullable: true),
                    FreeQuantity = table.Column<int>(type: "INTEGER", nullable: true),
                    MaxFree = table.Column<int>(type: "INTEGER", nullable: true),
                    GiftProductId = table.Column<int>(type: "INTEGER", nullable: true),
                    GiftName = table.Column<string>(type: "TEXT", maxLength: 120, nullable: true),
                    GiftCostCents = table.Column<int>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoyaltyRewards", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyEntries_Key",
                table: "LoyaltyEntries",
                column: "Key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyEntries_UserId",
                table: "LoyaltyEntries",
                column: "UserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LoyaltyEntries");

            migrationBuilder.DropTable(
                name: "LoyaltyPrograms");

            migrationBuilder.DropTable(
                name: "LoyaltyRewards");

            migrationBuilder.DropColumn(
                name: "RewardId",
                table: "PromoCodes");

            migrationBuilder.DropColumn(
                name: "RewardPoints",
                table: "PromoCodes");

            migrationBuilder.DropColumn(
                name: "IsReward",
                table: "Orders");
        }
    }
}
