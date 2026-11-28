using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Images;
using AirbaseBakery.Core.Models;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages.Owner;

public class ProductsModel(StoreDbContext db, ImageUploads images) : PageModel
{
    public List<Product> Products { get; private set; } = [];

    public async Task OnGetAsync() =>
        Products = await db.Products.AsNoTracking().OrderByDescending(p => p.IsAvailable).ThenBy(p => p.Name).ToListAsync();

    public async Task<IActionResult> OnPostToggleAsync(int id)
    {
        var product = await db.Products.FindAsync(id);
        if (product is null) return NotFound();
        product.IsAvailable = !product.IsAvailable;
        await db.SaveChangesAsync();
        TempData.Success(product.IsAvailable ? $"{product.Name} is now showing in the shop." : $"{product.Name} is now hidden from the shop.");
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDeleteAsync(int id)
    {
        var product = await db.Products.FindAsync(id);
        if (product is null) return NotFound();
        db.Products.Remove(product);
        await db.SaveChangesAsync();
        // Past orders keep their own copy of the name and price, so deleting a listing never changes order history.
        await images.DeleteAsync(product.ImagePath);
        TempData.Success($"{product.Name} was deleted.");
        return RedirectToPage();
    }
}
