using AirbaseBakery.UI.Infrastructure;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages;

public class IndexModel(StoreDbContext db, StoreCalendar calendar, SiteCopyReader copy) : PageModel
{
    public List<Product> Featured { get; private set; } = [];
    public SiteCopy Copy { get; private set; } = new();
    public List<Testimonial> Testimonials { get; private set; } = [];
    public int NoticeDays { get; private set; }

    public async Task OnGetAsync()
    {
        // Owner-picked favorites; until any are picked, fall back to bakes with photos first.
        IQueryable<Product> shop = db.Products.AsNoTracking()
            .Include(p => p.Images)
            .Where(p => p.IsAvailable && p.PriceCents > 0);
        Featured = await shop.Where(p => p.IsFavorite)
            .OrderBy(p => p.DisplayOrder ?? int.MaxValue)
            .ThenBy(p => p.Name)
            .ThenBy(p => p.Id)
            .Take(Owner.BakeFavorites.Limit)
            .ToListAsync();
        if (Featured.Count == 0)
        {
            Featured = await shop.OrderBy(p => p.DisplayOrder ?? int.MaxValue)
                .ThenBy(p => p.ImagePath == null)
                .ThenBy(p => p.Name)
                .ThenBy(p => p.Id)
                .Take(3)
                .ToListAsync();
        }

        Copy = await copy.GetAsync();
        Testimonials = await db.Testimonials.AsNoTracking().OrderBy(t => t.Id).ToListAsync();
        NoticeDays = await calendar.GetNoticeDaysAsync();
    }
}