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

    public async Task OnGetAsync()
    {
        Products = await db.Products.AsNoTracking()
            .OrderBy(p => p.DisplayOrder ?? int.MaxValue)
            .ThenBy(p => p.Name)
            .ThenBy(p => p.Id)
            .ToListAsync();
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

        if (!product.HasPhoto)
        {
            TempData.Error($"Add a photo of {product.Name} first. Then you can unarchive it.");
            return RedirectToPage();
        }

        product.SetArchived(product.IsAvailable, await calendar.GetSeasonsAsync(), Today);
        List<DateOnly> dates = await db.PickupDays.Where(d => d.Date >= Today && d.Items.Any(i => i.ProductId == id)).OrderBy(d => d.Date).Select(d => d.Date).ToListAsync();
        await db.SaveChangesAsync();
        TempData.Success(
            product.IsAvailable
                ? $"{product.Name} is back in the catalog, and customers can request it."
                : $"{product.Name} is archived. Customers can't see it in the catalog or request it." +
                  (dates.Count > 0 ? $" It's still for sale on {string.Join(", ", dates.Select(Format.ShortDate))}." : string.Empty));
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
            TempData.Error($"{product.Name} is part of a request, so it can't be deleted. Archive it instead, and customers won't see it.");
            return RedirectToPage();
        }

        if (await db.OrderItems.AnyAsync(i => i.ProductId == id &&
                (i.Order.PaymentStatus == PaymentStatuses.Pending ||
                 (i.Order.PaymentStatus == PaymentStatuses.Paid && FulfillmentStatuses.Open.Contains(i.Order.FulfillmentStatus)))))
        {
            TempData.Error($"{product.Name} is in orders you still have to bake or hand over, so its recipe is needed. Archive it instead, and customers won't see it.");
            return RedirectToPage();
        }

        List<DateOnly> dates = await db.PickupDays.Where(d => d.Date >= Today && d.Items.Any(i => i.ProductId == id)).OrderBy(d => d.Date).Select(d => d.Date).ToListAsync();
        db.Products.Remove(product);
        await db.SaveChangesAsync();
        // Past orders keep their own copy of the name and price, so deleting a listing never changes order history.
        await images.DeleteUnusedAsync(
            db,
            product.Images.Select(i => i.ImagePath).Append(product.ImagePath).Append(product.TopDownImagePath));

        TempData.Success($"{product.Name} was deleted." + (dates.Count > 0 ? $" It's off the lineup for {string.Join(", ", dates.Select(Format.ShortDate))}." : string.Empty));
        return RedirectToPage();
    }
}