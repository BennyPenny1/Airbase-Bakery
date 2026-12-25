using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AirbaseBakery.Core.Data.SqlServerMigrations
{
    /// <inheritdoc />
    public partial class AddRefundQuestion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Not seed data: a live site may already use the next id for a question the owner added. Second in the list,
            // and left out if the owner has written one about refunds.
            const string noneYet = "NOT EXISTS (SELECT 1 FROM CommonQuestions WHERE Question LIKE '%refund%')";
            migrationBuilder.Sql($"UPDATE CommonQuestions SET SortOrder = SortOrder + 1 WHERE SortOrder >= 2 AND {noneYet}");
            migrationBuilder.Sql(
                $"""
                 INSERT INTO CommonQuestions (Question, Answer, SortOrder)
                 SELECT N'Can I cancel and get a refund?',
                        N'Yes, until the last day to cancel for your pickup date. You''ll see that day in your cart, before you pay and with your order. Cancel by then and you get all your money back: open your order and choose Cancel & refund.' + NCHAR(10) + NCHAR(10) + N'After that day, all orders are final, because that''s when I start buying ingredients and getting ready to bake. For a custom order, send me a message instead.',
                        2
                 WHERE {noneYet}
                 """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM CommonQuestions WHERE Question = 'Can I cancel and get a refund?'");
        }
    }
}
