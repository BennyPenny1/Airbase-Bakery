namespace AirbaseBakery.Core.Models;

public static class IngredientCategories
{
    public const string Baking = "Baking";
    public const string Dairy = "Dairy";
    public const string Produce = "Produce";
    public const string Flavorings = "Spices & Flavorings";
    public const string Packaging = "Packaging";
    public const string Other = "Other";

    public static readonly IReadOnlyList<string> All =
        [Baking, Dairy, Produce, Flavorings, Packaging, Other];
}
