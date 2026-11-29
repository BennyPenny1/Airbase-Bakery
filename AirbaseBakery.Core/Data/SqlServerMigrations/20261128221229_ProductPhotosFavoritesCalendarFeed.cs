using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AirbaseBakery.Core.Data.SqlServerMigrations;

/// <inheritdoc />
public partial class ProductPhotosFavoritesCalendarFeed : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            "CalendarFeedToken",
            "StoreSettings",
            "nvarchar(64)",
            maxLength: 64,
            nullable: true);

        migrationBuilder.AddColumn<bool>("IsFavorite", "Products", "bit", nullable: false, defaultValue: false);

        migrationBuilder.AddColumn<int>("NoticeDaysOverride", "Products", "int", nullable: true);

        migrationBuilder.CreateTable(
            "CustomRequestImages",
            table => new
            {
                Id = table.Column<int>("int", nullable: false).Annotation("SqlServer:Identity", "1, 1"),
                CustomRequestId = table.Column<int>("int", nullable: false),
                ImagePath = table.Column<string>("nvarchar(64)", maxLength: 64, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_CustomRequestImages", x => x.Id);
                table.ForeignKey(
                    "FK_CustomRequestImages_CustomRequests_CustomRequestId",
                    x => x.CustomRequestId,
                    "CustomRequests",
                    "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            "ProductImages",
            table => new
            {
                Id = table.Column<int>("int", nullable: false).Annotation("SqlServer:Identity", "1, 1"),
                ProductId = table.Column<int>("int", nullable: false),
                ImagePath = table.Column<string>("nvarchar(64)", maxLength: 64, nullable: false),
                SortOrder = table.Column<int>("int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProductImages", x => x.Id);
                table.ForeignKey(
                    "FK_ProductImages_Products_ProductId",
                    x => x.ProductId,
                    "Products",
                    "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            "IX_CustomRequestImages_CustomRequestId",
            "CustomRequestImages",
            "CustomRequestId");

        migrationBuilder.CreateIndex("IX_CustomRequestImages_ImagePath", "CustomRequestImages", "ImagePath");

        migrationBuilder.CreateIndex("IX_ProductImages_ImagePath", "ProductImages", "ImagePath");

        migrationBuilder.CreateIndex("IX_ProductImages_ProductId", "ProductImages", "ProductId");

        // Existing products: their single photo becomes the first (cover) slideshow photo.
        migrationBuilder.Sql(
            "INSERT INTO ProductImages (ProductId, ImagePath, SortOrder) SELECT Id, ImagePath, 0 FROM Products WHERE ImagePath IS NOT NULL;");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable("CustomRequestImages");

        migrationBuilder.DropTable("ProductImages");

        migrationBuilder.DropColumn("CalendarFeedToken", "StoreSettings");

        migrationBuilder.DropColumn("IsFavorite", "Products");

        migrationBuilder.DropColumn("NoticeDaysOverride", "Products");
    }
}