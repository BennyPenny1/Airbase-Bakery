using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages;

public class AboutModel(StoreDbContext db) : PageModel
{
    public List<GalleryImage> Slides { get; set; } = new();

    public async Task OnGetAsync()
    {
        Slides = await db.GalleryImages.AsNoTracking().OrderBy(g => g.SortOrder).ThenBy(g => g.Id).ToListAsync();
    }
}