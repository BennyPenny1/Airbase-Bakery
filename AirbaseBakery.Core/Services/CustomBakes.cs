using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Services;

/// <summary>What the owner types to put a custom bake in the catalog.</summary>
public class NewBakeInput
{
    public string? Name { get; set; }
    public decimal? StandardPrice { get; set; }
    public decimal? BakeCost { get; set; }
    public string? Description { get; set; }
}

/// <summary>Custom bakes people asked for that the owner still has to answer, and putting them in the catalog.</summary>
public static class CustomBakes
{
    /// <summary>Those for whichever date comes next, and those for this one.</summary>
    public static IQueryable<CustomRequest> Waiting(StoreDbContext db, int? pickupDayId) => db.CustomRequests.Where(r =>
        r.RequestType == CustomRequestTypes.CustomBake && r.Status == CustomRequestStatuses.New &&
        (r.TargetPickupDayId == null || r.TargetPickupDayId == pickupDayId));

    /// <summary>Adds the bake, archived, so only the date or order the owner puts it on sells it.</summary>
    /// <returns>The bake, or what is wrong with each box of <see cref="NewBakeInput"/>.</returns>
    public static async Task<(Product? Bake, Dictionary<string, string> Problems)> AddToCatalogAsync(
        StoreDbContext db, CustomRequest request, NewBakeInput typed, CancellationToken cancellationToken = default)
    {
        var problems = new Dictionary<string, string>();
        string name = (typed.Name ?? string.Empty).Trim(), description = (typed.Description ?? string.Empty).Trim(), lowered = name.ToLower();
        if (name.Length is 0 or > 200)
        {
            problems[nameof(typed.Name)] = name.Length == 0 ? "Enter a name for the custom bake." : "Bake name must be 200 characters or fewer.";
        }
        else if (await db.Products.AnyAsync(p => p.Name.ToLower() == lowered, cancellationToken))
        {
            problems[nameof(typed.Name)] = $"{name} is already in your catalog. Choose it below, or use a different name.";
        }

        if (typed.StandardPrice is null or < 0.50m or > 100000m)
        {
            problems[nameof(typed.StandardPrice)] = "Enter a price between $0.50 and $100,000.";
        }

        if (typed.BakeCost is < 0m or > 100000m)
        {
            problems[nameof(typed.BakeCost)] = "Enter a bake cost between $0 and $100,000, or leave blank.";
        }

        if (description.Length > 4000)
        {
            problems[nameof(typed.Description)] = "Description must be 4,000 characters or fewer.";
        }

        if (problems.Count > 0)
        {
            return (null, problems);
        }

        var bake = new Product
        {
            Name = name,
            Description = description,
            PriceCents = Format.Cents(typed.StandardPrice!.Value),
            UnitCostCents = Format.Cents(typed.BakeCost),
            CostFromRecipe = typed.BakeCost is null,
            MinimumQuantity = 1,
            IsAvailable = false
        };
        db.Products.Add(bake);
        await db.SaveChangesAsync(cancellationToken);
        request.CatalogProductId = bake.Id;
        await db.SaveChangesAsync(cancellationToken);
        return (bake, problems);
    }
}
