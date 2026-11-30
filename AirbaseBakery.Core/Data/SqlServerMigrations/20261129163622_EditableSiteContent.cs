using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AirbaseBakery.Core.Data.SqlServerMigrations
{
    /// <inheritdoc />
    public partial class EditableSiteContent : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SiteCopy",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    HomeAboutHeading = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    HomeAboutBody = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    AboutHeading = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    AboutIntro = table.Column<string>(type: "nvarchar(600)", maxLength: 600, nullable: false),
                    AboutBody = table.Column<string>(type: "nvarchar(max)", maxLength: 6000, nullable: false),
                    AboutVerse = table.Column<string>(type: "nvarchar(600)", maxLength: 600, nullable: true),
                    AboutVerseReference = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    FooterAbout = table.Column<string>(type: "nvarchar(600)", maxLength: 600, nullable: false),
                    FooterVerse = table.Column<string>(type: "nvarchar(600)", maxLength: 600, nullable: true),
                    FooterVerseReference = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SiteCopy", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Testimonials",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Quote = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    Attribution = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Testimonials", x => x.Id);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SiteCopy");

            migrationBuilder.DropTable(
                name: "Testimonials");
        }
    }
}
