using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Controllers;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages.Owner;

/// <summary>The owner's words in one email that goes out by itself. Blank is the usual words.</summary>
public class EmailWordsModel(StoreDbContext db, EmailSamples samples) : PageModel
{
    [BindProperty]
    public EmailWordsInput Input { get; set; } = new();

    public AutomaticEmail Email { get; private set; } = null!;

    public EmailSample Sample => EmailSamples.All.First(s => s.Key == Email.Key);

    public EmailWordsOptions Options => new()
    {
        IsAutomatic = true,
        Usual = new EmailWordsInput { Headline = Email.Headline, Body = Email.Body, Ending = Email.Ending },
        Parts = Email.Parts.Select(p => (p, p switch
        {
            "Order" => "the order number",
            "When" => "today, tomorrow or on Friday",
            "Request" => "what they asked for, such as bake request",
            "Topic" => "what your message is about",
            _ => null
        })).ToList()
    };

    public async Task<IActionResult> OnGetAsync(string? key)
    {
        if (!Find(key))
        {
            return NotFound();
        }

        if (await db.EmailWords.AsNoTracking().SingleOrDefaultAsync(w => w.EmailKey == Email.Key) is { } saved)
        {
            Input = new EmailWordsInput { Headline = saved.Headline, Body = saved.Body, Ending = saved.Ending };
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAsync(string? key)
    {
        if (!Find(key))
        {
            return NotFound();
        }

        foreach ((string box, string? words) in new[] { ("Headline", Input.Headline), ("Body", Input.Body), ("Ending", Input.Ending) })
        {
            if (AutomaticEmails.UnknownPart(Email, words) is { } part)
            {
                ModelState.AddModelError($"Input.{box}", $"{part} can't be filled in here.");
            }
        }

        if (!ModelState.IsValid)
        {
            return Page();
        }

        await AutomaticEmails.SaveAsync(db, Email, Words);
        TempData.Success($"{Sample.Name} saved.");
        return RedirectToPage("/Owner/Emails", null, null, "samples");
    }

    /// <summary>The email with what is on the page now, and made-up details.</summary>
    public async Task<IActionResult> OnPostPreviewAsync(string? key) =>
        Find(key) ? new JsonResult(new { html = await samples.PreviewAsync(Words, SearchEngineController.Origin(Request)) }) : NotFound();

    private EmailWords Words => new() { EmailKey = Email.Key, Headline = Input.Headline, Body = Input.Body, Ending = Input.Ending };

    private bool Find(string? key)
    {
        if (AutomaticEmails.Find(key) is not { } email)
        {
            return false;
        }

        Email = email;
        return true;
    }
}
