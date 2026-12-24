using System.ComponentModel.DataAnnotations;

namespace AirbaseBakery.Core.Models;

/// <summary>A question and answer on the Contact page, managed by the owner.</summary>
public sealed class CommonQuestion
{
    public int Id { get; set; }

    [Required]
    [StringLength(200)]
    public string Question { get; set; } = string.Empty;

    [Required]
    [StringLength(2000)]
    public string Answer { get; set; } = string.Empty;

    public int SortOrder { get; set; }

    /// <summary>The questions a new site starts with. They are ordinary rows, so removed ones stay removed.</summary>
    internal static CommonQuestion[] StartingQuestions =>
    [
        new()
        {
            Id = 1, SortOrder = 1,
            Question = "How do pickup dates work?",
            Answer = "I bake for scheduled pickup dates. Choose your preferred date on the Order page to see which flavors are available and how many rolls remain."
        },
        new()
        {
            Id = 2, SortOrder = 2,
            Question = "Do you offer custom flavors or large event trays?",
            Answer = "Yes! Use the custom order form to share your date, headcount, flavors, and inspiration photos. Squadron breakfasts, baby showers, and holidays are always welcome."
        },
        new()
        {
            Id = 3, SortOrder = 3,
            Question = "What about food allergies?",
            Answer = "Each bake lists its allergens and full ingredients in the lineup. Because everything is made in a home kitchen that handles wheat, dairy, eggs, and nuts, please reach out before ordering if you have a severe allergy."
        },
        new()
        {
            Id = 4, SortOrder = 4,
            Question = "Can I get delivery instead of pickup?",
            Answer = "Online orders are for free local pickup. If you need local delivery or a short-notice bake, send me a message above first and I'll let you know if I can make it work."
        },
    ];
}
