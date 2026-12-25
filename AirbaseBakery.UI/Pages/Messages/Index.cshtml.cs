using System.Security.Claims;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages.Messages;

/// <summary>A signed-in customer's conversations with the bakery.</summary>
[Authorize]
public class IndexModel(StoreDbContext db, Conversations conversations) : PageModel
{
    public List<Conversation> Conversations { get; private set; } = [];

    public async Task OnGetAsync()
    {
        string? userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        Conversations = await db.Conversations.AsNoTracking()
            .Include(c => c.Messages.OrderByDescending(m => m.Id).Take(1))
            .Where(c => c.CustomerId == userId && c.Messages.Any())
            .OrderByDescending(c => c.Messages.Max(m => m.Id))
            .ToListAsync();
    }

    /// <summary>Opens the conversation about one of their own orders or requests, starting it the first time.</summary>
    public async Task<IActionResult> OnPostAboutAsync(int? orderId, int? requestId)
    {
        string? userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        Conversation? conversation = null;
        if (orderId is { } order && await db.Orders.AnyAsync(o => o.Id == order && o.CustomerId == userId))
        {
            conversation = await conversations.AboutOrderAsync(order);
        }
        else if (requestId is { } request && await db.CustomRequests.AnyAsync(r => r.Id == request && r.CustomerId == userId))
        {
            conversation = await conversations.AboutRequestAsync(request);
        }

        return conversation is null ? NotFound() : RedirectToPage("/Messages/Thread", new { token = conversation.Token });
    }
}
