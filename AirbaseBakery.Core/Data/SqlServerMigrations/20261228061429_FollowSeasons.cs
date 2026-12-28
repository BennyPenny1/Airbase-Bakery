using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AirbaseBakery.Core.Data.SqlServerMigrations
{
    /// <inheritdoc />
    public partial class FollowSeasons : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "WasInSeason",
                table: "Products",
                type: "bit",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "WasInSeason",
                table: "Products");
        }
    }
}
