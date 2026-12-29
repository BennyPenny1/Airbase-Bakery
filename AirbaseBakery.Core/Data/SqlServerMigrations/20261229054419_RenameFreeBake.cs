using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AirbaseBakery.Core.Data.SqlServerMigrations
{
    /// <inheritdoc />
    public partial class RenameFreeBake : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The reward customers get for points is any bake, not only a roll.
            migrationBuilder.Sql("UPDATE LoyaltyRewards SET Title = REPLACE(Title, 'free roll', 'free bake') WHERE Title IS NOT NULL");
            migrationBuilder.Sql("UPDATE PromoCodes SET Title = REPLACE(Title, 'free roll', 'free bake') WHERE RewardId IS NOT NULL AND Title IS NOT NULL");
            migrationBuilder.Sql("UPDATE Orders SET PromoName = REPLACE(PromoName, 'free roll', 'free bake') WHERE IsReward = 1 AND PromoName IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("UPDATE LoyaltyRewards SET Title = REPLACE(Title, 'free bake', 'free roll') WHERE Title IS NOT NULL");
            migrationBuilder.Sql("UPDATE PromoCodes SET Title = REPLACE(Title, 'free bake', 'free roll') WHERE RewardId IS NOT NULL AND Title IS NOT NULL");
            migrationBuilder.Sql("UPDATE Orders SET PromoName = REPLACE(PromoName, 'free bake', 'free roll') WHERE IsReward = 1 AND PromoName IS NOT NULL");
        }
    }
}
