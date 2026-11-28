using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace AirbaseBakery.UI.Pages;

public class CustomRequestModel(StoreDbContext db, TimeProvider clock) : PageModel
{
    [BindProperty] public RequestInput Input { get; set; } = new();

    public class RequestInput
    {
        [Required, StringLength(200)] public string Name { get; set; } = "";
        [Required, EmailAddress, StringLength(254)] public string Email { get; set; } = "";
        [Display(Name = "Approximate date")] public DateOnly? ApproximateDate { get; set; }
        [Required, StringLength(5000)] public string Description { get; set; } = "";
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!ModelState.IsValid) return Page();
        db.CustomRequests.Add(new CustomRequest
        {
            CustomerId = User.FindFirstValue(ClaimTypes.NameIdentifier),
            Name = Input.Name.Trim(), Email = Input.Email.Trim(), ApproximateDate = Input.ApproximateDate,
            Description = Input.Description.Trim(), CreatedAt = clock.GetUtcNow()
        });
        await db.SaveChangesAsync();
        return RedirectToPage("/CustomRequestSent");
    }
}