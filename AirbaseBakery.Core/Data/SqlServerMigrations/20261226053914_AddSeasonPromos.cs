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
            migrationBuilder.DropColumn(
                name: "Description",
                table: "PromoCodes");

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

            migrationBuilder.AddColumn<string>(
                name: "Description",
                table: "PromoCodes",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);
        }
    }
}
