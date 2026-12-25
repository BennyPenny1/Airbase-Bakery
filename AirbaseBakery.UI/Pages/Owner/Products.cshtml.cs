using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Images;
using AirbaseBakery.Core.Models;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace AirbaseBakery.UI.Pages.Owner;

public class ProductsModel(StoreDbContext db, ImageUploads images) : PageModel
{
    public List<Product> Products { get; private set; } = [];
    public int FavoriteCount => Products.Count(p => p.IsFavorite);

    public async Task OnGetAsync() =>
        Products = await db.Products.AsNoTracking()
            .OrderBy(p => p.DisplayOrder ?? int.MaxValue)
            .ThenBy(p => p.Name)
            .ThenBy(p => p.Id)
            .ToListAsync();

    public async Task<IActionResult> OnPostReorderAsync(int[] bakeIds)
    {
        List<Product> products = await db.Products.ToListAsync();
        var byId = products.ToDictionary(p => p.Id);
        if (!ModelState.IsValid ||
            bakeIds.Length != products.Count ||
            bakeIds.Distinct().Count() != bakeIds.Length ||
            bakeIds.Any(id => !byId.ContainsKey(id)))
        {
            TempData.Error("The list of bakes changed. Refresh the order and try again.");
            return RedirectToPage();
        }

        for (int position = 0; position < bakeIds.Length; position++)
        {
            PropertyEntry<Product, int?> displayOrder = db.Entry(byId[bakeIds[position]]).Property(p => p.DisplayOrder);
            displayOrder.CurrentValue = position;
            displayOrder.IsModified = true;
        }

        await db.SaveChangesAsync();
        TempData.Success("Bake order saved.");
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostToggleAsync(int id)
    {
        Product? product = await db.Products.FindAsync(id);
        if (product is null)
        {
            return NotFound();
        }

        product.IsAvailable = !product.IsAvailable;
        await db.SaveChangesAsync();
        TempData.Success(
            product.IsAvailable
                ? $"{product.Name} is back. Customers can order it on the pickup dates it's on."
                : $"{product.Name} is put away. Customers can't order it until you bring it back.");
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostFavoriteAsync(int id)
    {
        Product? product = await db.Products.FindAsync(id);
        if (product is null)
        {
            return NotFound();
        }

        product.IsFavorite = !product.IsFavorite;
        if (!await BakeFavorites.SaveAsync(db, product))
        {
            TempData.Error(BakeFavorites.LimitMessage);
            return RedirectToPage();
        }

        TempData.Success(
            product.IsFavorite
                ? $"{product.Name} is now a customer favorite on the homepage."
                : $"{product.Name} is no longer a customer favorite.");
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDuplicateAsync(int id)
    {
        Product? source = await db.Products.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id);
        if (source is null)
        {
            return NotFound();
        }

        string copyName = source.Name.Length > 110
            ? $"{source.Name[..110]} (Copy)"
            : $"{source.Name} (Copy)";

        var copy = new Product
        {
            Name = copyName,
            Description = source.Description,
            PriceCents = source.PriceCents,
            RollingPriceStartQuantity = source.RollingPriceStartQuantity,
            RollingAdditionalPriceCents = source.RollingAdditionalPriceCents,
            UnitCostCents = source.UnitCostCents,
            MinimumQuantity = source.MinimumQuantity,
            NoticeDaysOverride = source.NoticeDaysOverride,
            ServingSize = source.ServingSize,
            Allergens = source.Allergens,
            Ingredients = source.Ingredients,
            SeasonKeys = source.SeasonKeys,
            IsAvailable = false,
            IsFavorite = false
        };
        db.Products.Add(copy);
        await db.SaveChangesAsync();

        TempData.Success($"This is a copy of {source.Name}. Customers can't order it until you turn on “Ready to sell”.");
        return RedirectToPage("/Owner/ProductEdit", new { id = copy.Id, });
    }

    public async Task<IActionResult> OnPostDeleteAsync(int id)
    {
        Product? product = await db.Products.Include(p => p.Images).FirstOrDefaultAsync(p => p.Id == id);
        if (product is null)
        {
            return NotFound();
        }

        db.Products.Remove(product);
        await db.SaveChangesAsync();
        // Past orders keep their own copy of the name and price, so deleting a listing never changes order history.
        await images.DeleteUnusedAsync(
            db,
            product.Images.Select(i => i.ImagePath).Append(product.ImagePath).Append(product.TopDownImagePath));

        TempData.Success($"{product.Name} was deleted.");
        return RedirectToPage();
    }
}