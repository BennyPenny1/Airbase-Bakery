using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AirbaseBakery.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class RemoveDaysOff : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // A date that was off stays off the website.
            migrationBuilder.Sql("UPDATE PickupDays SET IsPublished = 0 WHERE Date IN (SELECT Date FROM BlockedDates)");
            migrationBuilder.DropTable(
                name: "BlockedDates");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "BlockedDates",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Date = table.Column<DateOnly>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BlockedDates", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_BlockedDates_Date",
                table: "BlockedDates",
                column: "Date",
                unique: true);
        }
    }
}
