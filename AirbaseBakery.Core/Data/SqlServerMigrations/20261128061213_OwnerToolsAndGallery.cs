using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AirbaseBakery.Core.Data.SqlServerMigrations;

/// <inheritdoc />
public partial class OwnerToolsAndGallery : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTimeOffset>("HandledAt", "CustomRequests", "datetimeoffset", nullable: true);

        migrationBuilder.CreateTable(
            "GalleryImages",
            table => new
            {
                Id = table.Column<int>("int", nullable: false).Annotation("SqlServer:Identity", "1, 1"),
                ImagePath = table.Column<string>("nvarchar(64)", maxLength: 64, nullable: false),
                AltText = table.Column<string>("nvarchar(300)", maxLength: 300, nullable: false),
                Caption = table.Column<string>("nvarchar(300)", maxLength: 300, nullable: true),
                SortOrder = table.Column<int>("int", nullable: false)
            },
            constraints: table => { table.PrimaryKey("PK_GalleryImages", x => x.Id); });

        migrationBuilder.CreateIndex("IX_GalleryImages_SortOrder", "GalleryImages", "SortOrder");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable("GalleryImages");

        migrationBuilder.DropColumn("HandledAt", "CustomRequests");
    }
}