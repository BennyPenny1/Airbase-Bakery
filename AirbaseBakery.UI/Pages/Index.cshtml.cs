using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages;

public class IndexModel(StoreDbContext db, StoreCalendar calendar) : PageModel
{
    public List<Product> Featured { get; private set; } = [];
    public List<GalleryImage> Slides { get; private set; } = [];
    public int NoticeDays { get; private set; }

    public async Task OnGetAsync()
    {
        Featured = await db.Products.AsNoTracking().Where(p => p.IsAvailable && p.PriceCents > 0)
            .OrderBy(p => p.ImagePath == null).ThenBy(p => p.Name).Take(3).ToListAsync();
        Slides = await db.GalleryImages.AsNoTracking().OrderBy(g => g.SortOrder).ThenBy(g => g.Id).ToListAsync();
        NoticeDays = await calendar.GetNoticeDaysAsync();
    }
}
