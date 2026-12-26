using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Options;
using AirbaseBakery.Core.Security;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AirbaseBakery.UI.Pages.Messages;

/// <summary>One conversation, opened by its private link so guests can use it too.</summary>
public class ThreadModel(StoreDbContext db, Conversations conversations, IOptions<StripeOptions> site) : PageModel
{
    public Conversation Conversation { get; private set; } = null!;

    [BindProperty]
    [Required(ErrorMessage = "Write your message first.")]
    [StringLength(ConversationMessage.MaxLength, ErrorMessage = "That's a little long. Keep it under {1} characters.")]
    public string? Body { get; set; }

    public async Task<IActionResult> OnGetAsync(string token)
    {
        if (!await LoadAsync(token))
        {
            return NotFound();
        }

        // The owner reading a customer's link must not count as the customer having read it.
        if (User.IsInRole(Roles.Owner))
        {
            return RedirectToPage("/Owner/Messages/Thread", new { id = Conversation.Id });
        }

        // Written before they had an account. They have its private link and its address, so it's theirs to keep there.
        if (Conversation.CustomerId is null &&
            string.Equals(Conversation.Email, User.FindFirstValue(ClaimTypes.Email) ?? User.Identity?.Name, StringComparison.OrdinalIgnoreCase))
        {
            Conversation.CustomerId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        }

        Conversation.CustomerUnread = false;
        await db.SaveChangesAsync();

        return Page();
    }

    public async Task<IActionResult> OnPostAsync(string token)
    {
        if (!await LoadAsync(token))
        {
            return NotFound();
        }

        if (!ModelState.IsValid)
        {
            return Page();
        }

        await conversations.FromCustomerAsync(
            Conversation, Body!, Url.EmailedLink("/Owner/Messages/Thread", new { id = Conversation.Id }, site.Value));
        return RedirectToPage(null, null, new { token }, "reply");
    }

    private async Task<bool> LoadAsync(string token)
    {
        Conversation? found = await db.Conversations
            .Include(c => c.Messages.OrderBy(m => m.Id))
            .Include(c => c.Order!.Items)
            .Include(c => c.CustomRequest!.Order)
            .FirstOrDefaultAsync(c => c.Token == token);
        if (found is null)
        {
            return false;
        }

        Conversation = found;
        return true;
    }

    /// <summary>Only the account it belongs to sees the way back to its own lists.</summary>
    public bool IsMine => Conversation.CustomerId is { } id && id == User.FindFirstValue(ClaimTypes.NameIdentifier);
}
