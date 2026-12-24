using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AirbaseBakery.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddOkapiThemeColors : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AccentBlushColor",
                table: "SiteThemes",
                type: "TEXT",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AccentButterColor",
                table: "SiteThemes",
                type: "TEXT",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AccentCyanColor",
                table: "SiteThemes",
                type: "TEXT",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AccentFuchsiaColor",
                table: "SiteThemes",
                type: "TEXT",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AccentIceColor",
                table: "SiteThemes",
                type: "TEXT",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AccentLavenderColor",
                table: "SiteThemes",
                type: "TEXT",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AccentOrangeColor",
                table: "SiteThemes",
                type: "TEXT",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AccentSunflowerColor",
                table: "SiteThemes",
                type: "TEXT",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MidnightColor",
                table: "SiteThemes",
                type: "TEXT",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TertiaryColor",
                table: "SiteThemes",
                type: "TEXT",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WineColor",
                table: "SiteThemes",
                type: "TEXT",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AccentBlushColor",
                table: "SavedThemePalettes",
                type: "TEXT",
                maxLength: 16,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "AccentButterColor",
                table: "SavedThemePalettes",
                type: "TEXT",
                maxLength: 16,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "AccentCyanColor",
                table: "SavedThemePalettes",
                type: "TEXT",
                maxLength: 16,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "AccentFuchsiaColor",
                table: "SavedThemePalettes",
                type: "TEXT",
                maxLength: 16,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "AccentIceColor",
                table: "SavedThemePalettes",
                type: "TEXT",
                maxLength: 16,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "AccentLavenderColor",
                table: "SavedThemePalettes",
                type: "TEXT",
                maxLength: 16,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "AccentOrangeColor",
                table: "SavedThemePalettes",
                type: "TEXT",
                maxLength: 16,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "AccentSunflowerColor",
                table: "SavedThemePalettes",
                type: "TEXT",
                maxLength: 16,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "MidnightColor",
                table: "SavedThemePalettes",
                type: "TEXT",
                maxLength: 16,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "TertiaryColor",
                table: "SavedThemePalettes",
                type: "TEXT",
                maxLength: 16,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "WineColor",
                table: "SavedThemePalettes",
                type: "TEXT",
                maxLength: 16,
                nullable: false,
                defaultValue: "");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AccentBlushColor",
                table: "SiteThemes");

            migrationBuilder.DropColumn(
                name: "AccentButterColor",
                table: "SiteThemes");

            migrationBuilder.DropColumn(
                name: "AccentCyanColor",
                table: "SiteThemes");

            migrationBuilder.DropColumn(
                name: "AccentFuchsiaColor",
                table: "SiteThemes");

            migrationBuilder.DropColumn(
                name: "AccentIceColor",
                table: "SiteThemes");

            migrationBuilder.DropColumn(
                name: "AccentLavenderColor",
                table: "SiteThemes");

            migrationBuilder.DropColumn(
                name: "AccentOrangeColor",
                table: "SiteThemes");

            migrationBuilder.DropColumn(
                name: "AccentSunflowerColor",
                table: "SiteThemes");

            migrationBuilder.DropColumn(
                name: "MidnightColor",
                table: "SiteThemes");

            migrationBuilder.DropColumn(
                name: "TertiaryColor",
                table: "SiteThemes");

            migrationBuilder.DropColumn(
                name: "WineColor",
                table: "SiteThemes");

            migrationBuilder.DropColumn(
                name: "AccentBlushColor",
                table: "SavedThemePalettes");

            migrationBuilder.DropColumn(
                name: "AccentButterColor",
                table: "SavedThemePalettes");

            migrationBuilder.DropColumn(
                name: "AccentCyanColor",
                table: "SavedThemePalettes");

            migrationBuilder.DropColumn(
                name: "AccentFuchsiaColor",
                table: "SavedThemePalettes");

            migrationBuilder.DropColumn(
                name: "AccentIceColor",
                table: "SavedThemePalettes");

            migrationBuilder.DropColumn(
                name: "AccentLavenderColor",
                table: "SavedThemePalettes");

            migrationBuilder.DropColumn(
                name: "AccentOrangeColor",
                table: "SavedThemePalettes");

            migrationBuilder.DropColumn(
                name: "AccentSunflowerColor",
                table: "SavedThemePalettes");

            migrationBuilder.DropColumn(
                name: "MidnightColor",
                table: "SavedThemePalettes");

            migrationBuilder.DropColumn(
                name: "TertiaryColor",
                table: "SavedThemePalettes");

            migrationBuilder.DropColumn(
                name: "WineColor",
                table: "SavedThemePalettes");
        }
    }
}
