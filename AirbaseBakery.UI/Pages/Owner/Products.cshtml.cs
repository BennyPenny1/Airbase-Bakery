using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Images;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace AirbaseBakery.UI.Pages.Owner;

public class ProductsModel(StoreDbContext db, ImageUploads images, StoreCalendar calendar) : PageModel
{
    public const string JustAddedKey = "JustAddedBake";

    public List<Product> Products { get; private set; } = [];
    public int FavoriteCount => Products.Count(p => p.IsFavorite);

    public Product? JustAdded { get; private set; }
    public DateOnly Today => calendar.Today;

    /// <summary>Asked before archiving, for bakes on an upcoming pickup date.</summary>
    public Dictionary<int, string> ArchiveQuestions { get; private set; } = [];

    public async Task OnGetAsync()
    {
        Products = await db.Products.AsNoTracking()
            .OrderBy(p => p.DisplayOrder ?? int.MaxValue)
            .ThenBy(p => p.Name)
            .ThenBy(p => p.Id)
            .ToListAsync();
        ArchiveQuestions = await ArchiveWarning.ForAsync(db, Today);
        JustAdded = TempData[JustAddedKey] is int added ? Products.Find(p => p.Id == added) : null;
    }

    public async Task<IActionResult> OnPostReorderAsync(int[] bakeIds)
    {
        List<Product> products = await db.Products.ToListAsync();
        var byId = products.ToDictionary(p => p.Id);
        if (!ModelState.IsValid ||
            bakeIds.Length != products.Count ||
            bakeIds.Distinct().Count() != bakeIds.Length ||
            bakeIds.Any(id => !byId.ContainsKey(id)))
        {
            return new ConflictResult(); // the page says it didn't save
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
                : $"{product.Name} is archived. Customers can't see or order it until you unarchive it.");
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

    public async Task<IActionResult> OnPostDeleteAsync(int id)
    {
        Product? product = await db.Products.Include(p => p.Images).FirstOrDefaultAsync(p => p.Id == id);
        if (product is null)
        {
            return NotFound();
        }

        if (await db.CustomRequestItems.AnyAsync(i => i.ProductId == id))
        {
            TempData.Error($"{product.Name} is part of a custom request, so it can't be deleted. Archive it instead, and customers won't see it.");
            return RedirectToPage();
        }

        if (await db.OrderItems.AnyAsync(i => i.ProductId == id &&
                (i.Order.PaymentStatus == PaymentStatuses.Pending ||
                 (i.Order.PaymentStatus == PaymentStatuses.Paid && FulfillmentStatuses.Open.Contains(i.Order.FulfillmentStatus)))))
        {
            TempData.Error($"{product.Name} is in orders you still have to bake or hand over, so its recipe is needed. Archive it instead, and customers won't see it.");
            return RedirectToPage();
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