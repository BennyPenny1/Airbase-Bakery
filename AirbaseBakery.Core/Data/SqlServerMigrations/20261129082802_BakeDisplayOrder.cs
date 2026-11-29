using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AirbaseBakery.Core.Data.SqlServerMigrations
{
    /// <inheritdoc />
    public partial class BakeDisplayOrder : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "DisplayOrder",
                table: "Products",
                type: "int",
                nullable: true);

            // Keep the three favorites that would appear first in the existing storefront.
            migrationBuilder.Sql("""
                UPDATE Products
                SET IsFavorite = 0
                WHERE Id IN (
                    SELECT Id FROM (
                        SELECT Id, ROW_NUMBER() OVER (
                            ORDER BY CASE WHEN IsAvailable = 1 AND PriceCents > 0 THEN 0 ELSE 1 END, Name, Id
                        ) AS FavoriteRank
                        FROM Products
                        WHERE IsFavorite = 1
                    ) AS RankedFavorites
                    WHERE FavoriteRank > 3
                );
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DisplayOrder",
                table: "Products");
        }
    }
}
