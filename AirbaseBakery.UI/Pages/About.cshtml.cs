using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages;

public class AboutModel(SiteCopyReader copy, StoreDbContext db) : PageModel
{
    public SiteCopy Copy { get; private set; } = new();
    public string? PhotoPath { get; private set; }

    public async Task OnGetAsync()
    {
        Copy = await copy.GetAsync();
        if (!string.IsNullOrWhiteSpace(Copy.AboutPagePhotoPath))
        {
            PhotoPath = Copy.AboutPagePhotoPath;
        }
        else if (!string.IsNullOrWhiteSpace(Copy.AboutPhotoPath))
        {
            PhotoPath = Copy.AboutPhotoPath;
        }
        else if (!string.IsNullOrWhiteSpace(Copy.HeroPhotoPath))
        {
            PhotoPath = Copy.HeroPhotoPath;
        }
        else
        {
            PhotoPath = await db.Products.AsNoTracking()
                .Where(p => p.IsAvailable && p.ImagePath != null)
                .OrderBy(p => p.DisplayOrder ?? int.MaxValue)
                .ThenBy(p => p.Name)
                .Select(p => p.ImagePath)
                .FirstOrDefaultAsync();
        }
    }
}
