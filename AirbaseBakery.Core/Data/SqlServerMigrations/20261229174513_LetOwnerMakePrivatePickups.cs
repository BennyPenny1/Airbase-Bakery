using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AirbaseBakery.Core.Data.SqlServerMigrations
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
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "EmailBody",
                table: "CustomRequests",
                type: "nvarchar(4000)",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EmailHeadline",
                table: "CustomRequests",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EmailSubject",
                table: "CustomRequests",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "MadeByOwner",
                table: "CustomRequests",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "PhoneText",
                table: "CustomRequests",
                type: "nvarchar(180)",
                maxLength: 180,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PhoneTitle",
                table: "CustomRequests",
                type: "nvarchar(80)",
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
