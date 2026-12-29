using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AirbaseBakery.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class ChooseHowNotificationsArrive : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "ByEmail",
                table: "PickupReminderChoices",
                type: "INTEGER",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "ByPhone",
                table: "PickupReminderChoices",
                type: "INTEGER",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "NewsByPhone",
                table: "PickupReminderChoices",
                type: "INTEGER",
                nullable: false,
                defaultValue: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ByEmail",
                table: "PickupReminderChoices");

            migrationBuilder.DropColumn(
                name: "ByPhone",
                table: "PickupReminderChoices");

            migrationBuilder.DropColumn(
                name: "NewsByPhone",
                table: "PickupReminderChoices");
        }
    }
}
