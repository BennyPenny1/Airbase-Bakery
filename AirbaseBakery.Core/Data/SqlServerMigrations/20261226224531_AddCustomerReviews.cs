using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AirbaseBakery.Core.Data.SqlServerMigrations
{
    /// <inheritdoc />
    public partial class AddCustomerReviews : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsApproved",
                table: "Testimonials",
                type: "bit",
                nullable: false,
                defaultValue: true); // the ones already there were typed in by the owner

            migrationBuilder.AddColumn<int>(
                name: "OrderId",
                table: "Testimonials",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Testimonials_OrderId",
                table: "Testimonials",
                column: "OrderId",
                unique: true,
                filter: "[OrderId] IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_Testimonials_Orders_OrderId",
                table: "Testimonials",
                column: "OrderId",
                principalTable: "Orders",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Testimonials_Orders_OrderId",
                table: "Testimonials");

            migrationBuilder.DropIndex(
                name: "IX_Testimonials_OrderId",
                table: "Testimonials");

            migrationBuilder.DropColumn(
                name: "IsApproved",
                table: "Testimonials");

            migrationBuilder.DropColumn(
                name: "OrderId",
                table: "Testimonials");
        }
    }
}
