using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AirbaseBakery.Core.Data.SqlServerMigrations
{
    /// <inheritdoc />
    public partial class CorrectStartingQuestions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // By their words, not their number, so an answer the owner changed stays.
            migrationBuilder.Sql("UPDATE CommonQuestions SET Answer = 'Often, yes. Send me a private pickup request with your date, bakes, and photos. Squadron breakfasts, baby showers, and holidays are always welcome.' WHERE Answer = 'Yes! Send me a private pickup request with your date, headcount, bakes, and inspiration photos. Squadron breakfasts, baby showers, and holidays are always welcome.'");
            migrationBuilder.Sql("UPDATE CommonQuestions SET Answer = 'Allergens are under each bake in the lineup. If a bake doesn''t list any, ask me before you order. Everything is made in a home kitchen that handles wheat, dairy, eggs, and nuts, so please message me first if you have an allergy.' WHERE Answer = 'Each bake lists its allergens and full ingredients in the lineup. Because everything is made in a home kitchen that handles wheat, dairy, eggs, and nuts, please reach out before ordering if you have a severe allergy.'");
            migrationBuilder.Sql("UPDATE CommonQuestions SET Answer = REPLACE(Answer, 'For a custom bake, send me', 'For a private pickup or custom bake, send me') WHERE Question = 'Can I cancel and get a refund?'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("UPDATE CommonQuestions SET Answer = 'Yes! Send me a private pickup request with your date, headcount, bakes, and inspiration photos. Squadron breakfasts, baby showers, and holidays are always welcome.' WHERE Answer = 'Often, yes. Send me a private pickup request with your date, bakes, and photos. Squadron breakfasts, baby showers, and holidays are always welcome.'");
            migrationBuilder.Sql("UPDATE CommonQuestions SET Answer = 'Each bake lists its allergens and full ingredients in the lineup. Because everything is made in a home kitchen that handles wheat, dairy, eggs, and nuts, please reach out before ordering if you have a severe allergy.' WHERE Answer = 'Allergens are under each bake in the lineup. If a bake doesn''t list any, ask me before you order. Everything is made in a home kitchen that handles wheat, dairy, eggs, and nuts, so please message me first if you have an allergy.'");
            migrationBuilder.Sql("UPDATE CommonQuestions SET Answer = REPLACE(Answer, 'For a private pickup or custom bake, send me', 'For a custom bake, send me') WHERE Question = 'Can I cancel and get a refund?'");
        }
    }
}
