using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages.Owner;

public class RequestsModel(StoreDbContext db, TimeProvider clock) : PageModel
{
    public const string New = "new";
    public const string Handled = "handled";

    [BindProperty(SupportsGet = true)] public string Tab { get; set; } = New;
    public List<CustomRequest> Requests { get; private set; } = [];

    public async Task OnGetAsync()
    {
        var query = db.CustomRequests.AsNoTracking();
        Requests = Tab == Handled
            ? await query.Where(x => x.HandledAt != null).OrderByDescending(x => x.Id).Take(200).ToListAsync()
            : await query.Where(x => x.HandledAt == null).OrderBy(x => x.Id).ToListAsync();
    }

    public async Task<IActionResult> OnPostHandleAsync(int id, bool handled = true)
    {
        var request = await db.CustomRequests.FindAsync(id);
        if (request is null) return NotFound();
        request.HandledAt = handled ? clock.GetUtcNow() : null;
        await db.SaveChangesAsync();
        TempData.Success(handled ? $"Request from {request.Name} marked as handled." : $"Request from {request.Name} moved back to new.");
        return RedirectToPage(new { tab = Tab });
    }
}
