using System.Diagnostics;
using AirbaseBakery.Core.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages;

[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
[IgnoreAntiforgeryToken]
public class ErrorModel(StoreDbContext db) : PageModel
{
    public string? RequestId { get; set; }

    public bool ShowRequestId => !string.IsNullOrEmpty(RequestId);

    public bool IsMissingPage { get; private set; }

    public bool IsTooManyTries { get; private set; }

    /// <summary>A random bake from above. None when something broke, because that could be the database.</summary>
    public string? PhotoPath { get; private set; }

    /// <summary>A refused form ends up here as a POST.</summary>
    public Task OnPostAsync(int? code) => OnGetAsync(code);

    public async Task OnGetAsync(int? code)
    {
        IsMissingPage = code == StatusCodes.Status404NotFound;
        IsTooManyTries = code == StatusCodes.Status429TooManyRequests;
        if (IsMissingPage || IsTooManyTries)
        {
            string[] photos = await db.Products
                .Where(p => p.IsAvailable && (p.TopDownImagePath != null || p.ImagePath != null))
                .Select(p => p.TopDownImagePath ?? p.ImagePath!)
                .ToArrayAsync();
            PhotoPath = photos.Length == 0 ? null : Random.Shared.GetItems(photos, 1)[0];
            return;
        }

        RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier;
    }
}