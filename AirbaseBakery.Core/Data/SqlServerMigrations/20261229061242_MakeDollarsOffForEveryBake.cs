using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AirbaseBakery.Core.Data.SqlServerMigrations
{
    /// <inheritdoc />
    public partial class MakeDollarsOffForEveryBake : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Dollars off can no longer be limited to certain bakes.
            migrationBuilder.Sql("UPDATE PromoCodes SET BakeIds = '[]' WHERE AmountOffCents IS NOT NULL AND BakeIds <> '[]'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Which bakes they were is gone.
        }
    }
}
