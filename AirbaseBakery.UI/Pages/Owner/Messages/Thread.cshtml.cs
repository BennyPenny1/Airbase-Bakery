using System.ComponentModel.DataAnnotations;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Options;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AirbaseBakery.UI.Pages.Owner.Messages;

public class ThreadModel(StoreDbContext db, Conversations conversations, IOptions<StripeOptions> site) : PageModel
{
    public Conversation Conversation { get; private set; } = null!;

    [BindProperty]
    [Required(ErrorMessage = "Write your reply first.")]
    [StringLength(ConversationMessage.MaxLength, ErrorMessage = "That's a little long. Keep it under {1} characters.")]
    public string? Body { get; set; }

    public async Task<IActionResult> OnGetAsync(int id) => await LoadAsync(id) ? Page() : NotFound();

    public async Task<IActionResult> OnPostAsync(int id)
    {
        if (!await LoadAsync(id))
        {
            return NotFound();
        }

        if (!ModelState.IsValid)
        {
            return Page();
        }

        bool emailed = await conversations.FromBakeryAsync(
            Conversation, Body!, Url.EmailedLink("/Messages/Thread", new { token = Conversation.Token }, site.Value));
        if (emailed)
        {
            TempData.Success($"Sent. {Conversation.Name} gets it by email too.");
        }
        else
        {
            TempData.Error(Conversation.CustomerId is null
                ? $"Saved, but the email didn't go out, so {Conversation.Name} won't know. Try writing to {Conversation.Email} yourself."
                : $"Saved, but the email didn't go out. {Conversation.Name} will see it when they next visit the site.");
        }

        return RedirectToPage(new { id });
    }

    /// <param name="seen">The newest message that was on the page, so one that arrived since isn't put aside unread.</param>
    public async Task<IActionResult> OnPostDoneAsync(int id, int? seen)
    {
        int put = await db.Conversations
            .Where(c => c.Id == id && (seen == null || !c.Messages.Any(m => !m.FromBakery && m.Id > seen)))
            .ExecuteUpdateAsync(c => c.SetProperty(x => x.NeedsReply, false));
        if (put == 0)
        {
            TempData.Error("They just wrote again. Have a look first.");
            return RedirectToPage(new { id });
        }

        return RedirectToPage("/Owner/Messages/Index");
    }

    public async Task<IActionResult> OnPostDeleteAsync(int id)
    {
        await db.Conversations.Where(c => c.Id == id).ExecuteDeleteAsync();
        TempData.Success("Conversation deleted.");
        return RedirectToPage("/Owner/Messages/Index");
    }

    private async Task<bool> LoadAsync(int id)
    {
        Conversation? found = await db.Conversations
            .Include(c => c.Messages.OrderBy(m => m.Id))
            .Include(c => c.Order!.Items)
            .Include(c => c.CustomRequest!.Order!.Items)
            .AsSplitQuery()
            .FirstOrDefaultAsync(c => c.Id == id);
        if (found is null)
        {
            return false;
        }

        Conversation = found;
        return true;
    }
}
