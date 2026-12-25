using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages.Owner.Messages;

/// <summary>Every conversation with customers; the ones waiting for an answer come first, longest wait on top.</summary>
public class IndexModel(StoreDbContext db, Conversations conversations) : PageModel
{
    public List<Conversation> Waiting { get; private set; } = [];
    public List<Conversation> Answered { get; private set; } = [];

    public async Task OnGetAsync()
    {
        IQueryable<Conversation> all = db.Conversations.AsNoTracking()
            .Include(c => c.Messages.OrderByDescending(m => m.Id).Take(1))
            .Where(c => c.Messages.Any());
        Waiting = await all.Where(c => c.NeedsReply).OrderBy(c => c.Messages.Max(m => m.Id)).ToListAsync();
        Answered = await all.Where(c => !c.NeedsReply).OrderByDescending(c => c.Messages.Max(m => m.Id)).Take(100).ToListAsync();
    }

    /// <summary>Opens the conversation about an order, custom request or flavor request, starting it the first time.</summary>
    public async Task<IActionResult> OnPostAboutAsync(int? orderId, int? requestId, int? flavorsId)
    {
        Conversation? conversation = orderId is { } order ? await conversations.AboutOrderAsync(order)
            : requestId is { } request ? await conversations.AboutRequestAsync(request)
            : flavorsId is { } flavors ? await conversations.AboutFlavorsAsync(flavors)
            : null;
        return conversation is null ? NotFound() : RedirectToPage("/Owner/Messages/Thread", new { id = conversation.Id });
    }
}
