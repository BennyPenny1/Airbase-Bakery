using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AirbaseBakery.Core.Data.SqlServerMigrations
{
    /// <inheritdoc />
    public partial class AddPromoOffers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "BakeIds",
                table: "PromoCodes",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<int>(
                name: "BuyQuantity",
                table: "PromoCodes",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "FreeQuantity",
                table: "PromoCodes",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "GiftCostCents",
                table: "PromoCodes",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "GiftName",
                table: "PromoCodes",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "GiftProductId",
                table: "PromoCodes",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsAutomatic",
                table: "PromoCodes",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "MaxFree",
                table: "PromoCodes",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "MinimumCents",
                table: "PromoCodes",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "OncePerCustomer",
                table: "PromoCodes",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateOnly>(
                name: "StartsOn",
                table: "PromoCodes",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Title",
                table: "PromoCodes",
                type: "nvarchar(80)",
                maxLength: 80,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "GiftCostCents",
                table: "Orders",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "GiftName",
                table: "Orders",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PromoName",
                table: "Orders",
                type: "nvarchar(180)",
                maxLength: 180,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "BakeIds",
                table: "PromoCodes");

            migrationBuilder.DropColumn(
                name: "BuyQuantity",
                table: "PromoCodes");

            migrationBuilder.DropColumn(
                name: "FreeQuantity",
                table: "PromoCodes");

            migrationBuilder.DropColumn(
                name: "GiftCostCents",
                table: "PromoCodes");

            migrationBuilder.DropColumn(
                name: "GiftName",
                table: "PromoCodes");

            migrationBuilder.DropColumn(
                name: "GiftProductId",
                table: "PromoCodes");

            migrationBuilder.DropColumn(
                name: "IsAutomatic",
                table: "PromoCodes");

            migrationBuilder.DropColumn(
                name: "MaxFree",
                table: "PromoCodes");

            migrationBuilder.DropColumn(
                name: "MinimumCents",
                table: "PromoCodes");

            migrationBuilder.DropColumn(
                name: "OncePerCustomer",
                table: "PromoCodes");

            migrationBuilder.DropColumn(
                name: "StartsOn",
                table: "PromoCodes");

            migrationBuilder.DropColumn(
                name: "Title",
                table: "PromoCodes");

            migrationBuilder.DropColumn(
                name: "GiftCostCents",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "GiftName",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "PromoName",
                table: "Orders");
        }
    }
}
