using System.ComponentModel.DataAnnotations;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Email;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Controllers;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages.Owner;

/// <summary>Temporary: emails the link to the Christmas surprise. See <see cref="SupriseModel"/> for how to take it out.</summary>
public class SupriseEmailModel(StoreDbContext db, IEmailDelivery email, EmailBrand brand, ILogger<SupriseEmailModel> logger) : PageModel
{
    public string ButtonText => "Open your present";

    [BindProperty]
    [Required(ErrorMessage = "Enter an email address.")]
    [EmailAddress(ErrorMessage = "Enter a valid email address.")]
    [StringLength(254)]
    public string? To { get; set; }

    [BindProperty]
    [Required(ErrorMessage = "Enter a subject.")]
    [StringLength(150)]
    public string? Subject { get; set; } = "Merry Christmas!";

    [BindProperty]
    [Required(ErrorMessage = "Write a message.")]
    [StringLength(2000)]
    public string? Message { get; set; } = "I got you something. Press the button to open it.";

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return Page();
        }

        StoreSettings? settings = await db.StoreSettings.OrderBy(s => s.Id).FirstOrDefaultAsync(cancellationToken);
        if (settings is null)
        {
            db.StoreSettings.Add(settings = new StoreSettings { MinimumNoticeDays = StoreCalendar.DefaultNoticeDays });
        }

        settings.VisitorPassToken ??= VisitorPass.NewToken();
        await db.SaveChangesAsync(cancellationToken);

        string to = To!.Trim(), subject = Subject!.Trim(), message = Message!.Trim();
        string link = $"{SearchEngineController.Origin(Request)}/suprise?pass={settings.VisitorPassToken}";
        string html = EmailLayout.Render(
            await brand.GetLookAsync(cancellationToken), subject, EmailLayout.Paragraph(message) + EmailLayout.Button(link, ButtonText));
        try
        {
            await email.SendAsync(new EmailMessage(to, subject, $"{message}\n\n{ButtonText}: {link}", html), cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError(ex, "The surprise email was not sent");
            TempData.Error("It wasn't sent. " + EmailDeliveryException.From(ex).Message);
            return Page();
        }

        TempData.Success($"Sent to {to}.");
        return RedirectToPage();
    }
}
