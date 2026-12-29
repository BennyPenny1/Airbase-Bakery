using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AirbaseBakery.Core.Data.SqlServerMigrations
{
    /// <inheritdoc />
    public partial class ChooseMessageWords : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "AlsoPhones",
                table: "SeasonMessages",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "Headline",
                table: "SeasonMessages",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PhoneText",
                table: "SeasonMessages",
                type: "nvarchar(180)",
                maxLength: 180,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PhoneTitle",
                table: "SeasonMessages",
                type: "nvarchar(80)",
                maxLength: 80,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "AlsoPhones",
                table: "PromoCodes",
                type: "bit",
                nullable: false,
                defaultValue: true); // as those already waiting were going to

            migrationBuilder.AddColumn<string>(
                name: "EmailHeadline",
                table: "PromoCodes",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PhoneText",
                table: "PromoCodes",
                type: "nvarchar(180)",
                maxLength: 180,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PhoneTitle",
                table: "PromoCodes",
                type: "nvarchar(80)",
                maxLength: 80,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "AlsoPhones",
                table: "EmailCampaigns",
                type: "bit",
                nullable: false,
                defaultValue: true); // as those already waiting were going to

            migrationBuilder.AddColumn<string>(
                name: "PhoneText",
                table: "EmailCampaigns",
                type: "nvarchar(180)",
                maxLength: 180,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PhoneTitle",
                table: "EmailCampaigns",
                type: "nvarchar(80)",
                maxLength: 80,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AlsoPhones",
                table: "SeasonMessages");

            migrationBuilder.DropColumn(
                name: "Headline",
                table: "SeasonMessages");

            migrationBuilder.DropColumn(
                name: "PhoneText",
                table: "SeasonMessages");

            migrationBuilder.DropColumn(
                name: "PhoneTitle",
                table: "SeasonMessages");

            migrationBuilder.DropColumn(
                name: "AlsoPhones",
                table: "PromoCodes");

            migrationBuilder.DropColumn(
                name: "EmailHeadline",
                table: "PromoCodes");

            migrationBuilder.DropColumn(
                name: "PhoneText",
                table: "PromoCodes");

            migrationBuilder.DropColumn(
                name: "PhoneTitle",
                table: "PromoCodes");

            migrationBuilder.DropColumn(
                name: "AlsoPhones",
                table: "EmailCampaigns");

            migrationBuilder.DropColumn(
                name: "PhoneText",
                table: "EmailCampaigns");

            migrationBuilder.DropColumn(
                name: "PhoneTitle",
                table: "EmailCampaigns");
        }
    }
}
