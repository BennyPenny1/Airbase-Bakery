using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Images;
using AirbaseBakery.Core.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace AirbaseBakery.UI.Pages;

public class CustomRequestModel(StoreDbContext db, ImageUploads images, TimeProvider clock) : PageModel
{
    public const int MaxPhotos = 4;

    public string PhotoSizeLimit => images.SizeLimit;

    [BindProperty]
    public RequestInput Input { get; set; } = new();

    public class RequestInput
    {
        [Required]
        [StringLength(200)]
        public string Name { get; set; } = string.Empty;

        [Required]
        [EmailAddress]
        [RegularExpression(@"^[^\s?&#]+@[^\s?&#]+\.[^\s?&#]+$", ErrorMessage = "Enter a valid email address.")]
        [StringLength(254)]
        public string Email { get; set; } = string.Empty;

        [Display(Name = "Approximate date")]
        public DateOnly? ApproximateDate { get; set; }

        [Required]
        [StringLength(5000)]
        public string Description { get; set; } = string.Empty;

        [Display(Name = "Inspiration photos")]
        public List<IFormFile> Photos { get; set; } = [];
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var uploads = Input.Photos.Where(f => f.Length > 0).ToList();
        if (uploads.Count > MaxPhotos)
        {
            ModelState.AddModelError("Input.Photos", $"Attach up to {MaxPhotos} photos.");
        }

        if (!ModelState.IsValid)
        {
            return Page();
        }

        var saved = new List<string>();
        foreach (IFormFile upload in uploads)
        {
            try
            {
                await using Stream stream = upload.OpenReadStream();
                saved.Add(await images.SaveAsync(stream, upload.Length));
            }
            catch (InvalidDataException ex)
            {
                foreach (string name in saved)
                {
                    await images.DeleteAsync(name);
                }

                ModelState.AddModelError("Input.Photos", $"{upload.FileName}: {ex.Message}");
                return Page();
            }
        }

        db.CustomRequests.Add(
            new CustomRequest
            {
                CustomerId = User.FindFirstValue(ClaimTypes.NameIdentifier),
                Name = Input.Name.Trim(), Email = Input.Email.Trim(), ApproximateDate = Input.ApproximateDate,
                Description = Input.Description.Trim(), CreatedAt = clock.GetUtcNow(),
                Images = saved.Select(name => new CustomRequestImage { ImagePath = name, }).ToList()
            });
        await db.SaveChangesAsync();
        return RedirectToPage("/CustomRequestSent");
    }
}