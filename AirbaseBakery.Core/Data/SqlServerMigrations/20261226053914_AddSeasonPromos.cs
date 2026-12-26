using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AirbaseBakery.Core.Data.SqlServerMigrations
{
    /// <inheritdoc />
    public partial class AddSeasonPromos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // PromoCodes.Description is no longer used, but the version before this one still reads it while this one is
            // being deployed. Drop it in a later release.
            migrationBuilder.AddColumn<DateOnly>(
                name: "EmailOn",
                table: "PromoCodes",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SeasonKey",
                table: "PromoCodes",
                type: "nvarchar(40)",
                maxLength: 40,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "EmailOn",
                table: "PromoCodes");

            migrationBuilder.DropColumn(
                name: "SeasonKey",
                table: "PromoCodes");
        }
    }
}
