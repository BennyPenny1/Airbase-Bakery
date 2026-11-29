using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages;

public class CatalogModel(StoreDbContext db, StoreCalendar calendar) : PageModel
{
    public List<Product> Products { get; private set; } = [];
    public int NoticeDays { get; private set; }

    public async Task OnGetAsync()
    {
        Products = await db.Products.AsNoTracking()
            .Include(p => p.Images)
            .Where(p => p.IsAvailable && p.PriceCents > 0)
            .OrderBy(p => p.DisplayOrder ?? int.MaxValue)
            .ThenBy(p => p.Name)
            .ThenBy(p => p.Id)
            .ToListAsync();
        NoticeDays = await calendar.GetNoticeDaysAsync();
    }
}