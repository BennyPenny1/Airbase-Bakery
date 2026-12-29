using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AirbaseBakery.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class LetOwnerMakePrivatePickups : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "AlsoPhones",
                table: "CustomRequests",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "EmailBody",
                table: "CustomRequests",
                type: "TEXT",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EmailHeadline",
                table: "CustomRequests",
                type: "TEXT",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EmailSubject",
                table: "CustomRequests",
                type: "TEXT",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "MadeByOwner",
                table: "CustomRequests",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "PhoneText",
                table: "CustomRequests",
                type: "TEXT",
                maxLength: 180,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PhoneTitle",
                table: "CustomRequests",
                type: "TEXT",
                maxLength: 80,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AlsoPhones",
                table: "CustomRequests");

            migrationBuilder.DropColumn(
                name: "EmailBody",
                table: "CustomRequests");

            migrationBuilder.DropColumn(
                name: "EmailHeadline",
                table: "CustomRequests");

            migrationBuilder.DropColumn(
                name: "EmailSubject",
                table: "CustomRequests");

            migrationBuilder.DropColumn(
                name: "MadeByOwner",
                table: "CustomRequests");

            migrationBuilder.DropColumn(
                name: "PhoneText",
                table: "CustomRequests");

            migrationBuilder.DropColumn(
                name: "PhoneTitle",
                table: "CustomRequests");
        }
    }
}
