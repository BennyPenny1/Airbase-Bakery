using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AirbaseBakery.Core.Data.SqlServerMigrations;

/// <inheritdoc />
public partial class StripePaymentIntents : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>("StripePaymentIntentId", "Orders", "nvarchar(450)", nullable: true);

        migrationBuilder.CreateIndex(
            "IX_Orders_StripePaymentIntentId",
            "Orders",
            "StripePaymentIntentId",
            unique: true,
            filter: "[StripePaymentIntentId] IS NOT NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex("IX_Orders_StripePaymentIntentId", "Orders");

        migrationBuilder.DropColumn("StripePaymentIntentId", "Orders");
    }
}