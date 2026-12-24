using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Images;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace AirbaseBakery.UI.Pages;

public class CustomRequestModel(
    StoreDbContext db,
    ImageUploads images,
    OrderNotifications notifications,
    TimeProvider clock) : PageModel
{
    public const int MaxPhotos = 4;

    public string PhotoSizeLimit => images.SizeLimit;

    [BindProperty(SupportsGet = true)]
    public string? Reason { get; set; }

    public bool IsCustomDateRequest =>
        string.Equals(Reason, "date", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(Input.RequestType, CustomRequestTypes.CustomDate, StringComparison.OrdinalIgnoreCase);

    [BindProperty]
    public RequestInput Input { get; set; } = new();

    public void OnGet()
    {
        Input.RequestType = string.Equals(Reason, "date", StringComparison.OrdinalIgnoreCase)
            ? CustomRequestTypes.CustomDate
            : CustomRequestTypes.CustomBake;

        if (User.Identity?.IsAuthenticated == true && string.IsNullOrWhiteSpace(Input.Email))
        {
            Input.Email = User.FindFirstValue(ClaimTypes.Email) ?? User.Identity.Name ?? string.Empty;
        }
    }

    public class RequestInput
    {
        [StringLength(32)]
        public string RequestType { get; set; } = CustomRequestTypes.CustomBake;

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
        string requestType = string.Equals(Input.RequestType, CustomRequestTypes.CustomDate, StringComparison.OrdinalIgnoreCase) ||
                             (string.IsNullOrWhiteSpace(Input.RequestType) && string.Equals(Reason, "date", StringComparison.OrdinalIgnoreCase))
            ? CustomRequestTypes.CustomDate
            : CustomRequestTypes.CustomBake;
        Input.RequestType = requestType;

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

        var request = new CustomRequest
        {
            CustomerId = User.FindFirstValue(ClaimTypes.NameIdentifier),
            Name = Input.Name.Trim(),
            Email = Input.Email.Trim(),
            ApproximateDate = Input.ApproximateDate,
            Description = Input.Description.Trim(),
            RequestType = requestType,
            Status = CustomRequestStatuses.New,
            CreatedAt = clock.GetUtcNow(),
            Images = saved.Select(name => new CustomRequestImage { ImagePath = name, }).ToList()
        };

        db.CustomRequests.Add(request);
        await db.SaveChangesAsync();

        string adminUrl = Url.PageLink("/Owner/CustomRequests", values: new { reviewId = request.Id })
                          ?? $"{Request.Scheme}://{Request.Host}/Owner/CustomRequests?reviewId={request.Id}";
        await notifications.SendCustomRequestSubmittedAsync(request.Id, adminUrl, HttpContext.RequestAborted);

        return RedirectToPage("/CustomRequestSent");
    }
}