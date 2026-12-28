using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AirbaseBakery.Core.Data.SqlServerMigrations
{
    /// <inheritdoc />
    public partial class RewordStartingQuestions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Only where the first wording is still there: whatever the owner wrote stays.
            migrationBuilder.Sql("UPDATE CommonQuestions SET Answer = 'I bake for scheduled pickup dates. Choose your preferred date on the Order page to see what I''m baking and how many are left.' WHERE Answer = 'I bake for scheduled pickup dates. Choose your preferred date on the Order page to see which flavors are available and how many rolls remain.'");
            migrationBuilder.Sql("UPDATE CommonQuestions SET Answer = 'Yes! Send me a private pickup request with your date, headcount, bakes, and inspiration photos. Squadron breakfasts, baby showers, and holidays are always welcome.' WHERE Answer = 'Yes! Use the custom order form to share your date, headcount, flavors, and inspiration photos. Squadron breakfasts, baby showers, and holidays are always welcome.'");
            migrationBuilder.Sql("UPDATE CommonQuestions SET Question = 'Do you make custom bakes or large event trays?' WHERE Question = 'Do you offer custom flavors or large event trays?'");
            migrationBuilder.Sql("UPDATE CommonQuestions SET Answer = REPLACE(Answer, 'For a custom order, send me', 'For a custom bake, send me') WHERE Question = 'Can I cancel and get a refund?'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("UPDATE CommonQuestions SET Answer = 'I bake for scheduled pickup dates. Choose your preferred date on the Order page to see which flavors are available and how many rolls remain.' WHERE Answer = 'I bake for scheduled pickup dates. Choose your preferred date on the Order page to see what I''m baking and how many are left.'");
            migrationBuilder.Sql("UPDATE CommonQuestions SET Answer = 'Yes! Use the custom order form to share your date, headcount, flavors, and inspiration photos. Squadron breakfasts, baby showers, and holidays are always welcome.' WHERE Answer = 'Yes! Send me a private pickup request with your date, headcount, bakes, and inspiration photos. Squadron breakfasts, baby showers, and holidays are always welcome.'");
            migrationBuilder.Sql("UPDATE CommonQuestions SET Question = 'Do you offer custom flavors or large event trays?' WHERE Question = 'Do you make custom bakes or large event trays?'");
            migrationBuilder.Sql("UPDATE CommonQuestions SET Answer = REPLACE(Answer, 'For a custom bake, send me', 'For a custom order, send me') WHERE Question = 'Can I cancel and get a refund?'");
        }
    }
}
