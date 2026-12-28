using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Security.Claims;
using AirbaseBakery.Core.Cart;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Images;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Options;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AirbaseBakery.UI.Pages;

public class CustomRequestModel(
    StoreDbContext db,
    StoreCalendar calendar,
    PickupScheduleService schedule,
    ImageUploads images,
    OrderNotifications notifications,
    AlertSignups signups,
    Conversations conversations,
    IOptions<StripeOptions> site,
    TimeProvider clock) : PageModel
{
    /// <summary>In the request when the customer wants so many of a bake that is only in their note.</summary>
    public const string CustomBakeLine = "custom bake (see notes)";

    private const string BakesHeading = "Requested bakes:\n";
    private const string OldBakesHeading = "Requested flavors:\n"; // still in requests sent before 2027
    private const string NotesHeading = "\n\nNotes:\n";

    /// <summary>What the customer wrote themselves, without the list of bakes added in front of it, and how many custom bakes that list asks for.</summary>
    public static (string Note, string? CustomBakes) WrittenPart(string description)
    {
        string text = description.ReplaceLineEndings("\n");
        if (!text.StartsWith(BakesHeading, StringComparison.Ordinal) && !text.StartsWith(OldBakesHeading, StringComparison.Ordinal))
        {
            return (description, null);
        }

        int notes = text.IndexOf(NotesHeading, StringComparison.Ordinal);
        string list = notes < 0 ? text : text[..notes];
        string? custom = list.Split('\n').FirstOrDefault(l => l.EndsWith($" x {CustomBakeLine}", StringComparison.Ordinal));
        return (notes < 0 ? string.Empty : text[(notes + NotesHeading.Length)..], custom?[2..^$" x {CustomBakeLine}".Length]);
    }

    public const int MaxPhotos = 4;
    private const string ChooseAgain = "Please choose your photos again.";
    private const string NothingAsked = "Pick at least one bake, or describe your idea.";

    public string PhotoSizeLimit => images.SizeLimit;
    public long PhotoMaxBytes => images.MaxBytes;

    [BindProperty(SupportsGet = true)]
    public string? Reason { get; set; }

    [BindProperty(SupportsGet = true)]
    public int? ProductId { get; set; }

    public DateOnly Today => calendar.Today;

    /// <summary>Fewest bakes in all for a private pickup date; 1 when any amount is fine.</summary>
    public int PrivateMinimum { get; private set; } = 1;
    public List<Product> CatalogProducts { get; private set; } = [];
    public List<PickupDaySnapshot> OpenUpcomingPickups { get; private set; } = [];

    /// <summary>Anyone can see what there is to ask for, but sending a request takes an account.</summary>
    public bool SignedIn => User.Identity?.IsAuthenticated == true;

    /// <summary>Back here after signing in, on the same kind of request.</summary>
    public string ReturnUrl => Url.Page("/CustomRequest", new { reason = IsCustomDateRequest ? "date" : null, productId = ProductId })!;

    public bool IsCustomDateRequest =>
        string.Equals(Input.RequestType, CustomRequestTypes.CustomDate, StringComparison.OrdinalIgnoreCase);

    [BindProperty]
    public RequestInput Input { get; set; } = new();

    public async Task OnGetAsync()
    {
        await LoadContextAsync();

        Input.RequestType = string.Equals(Reason, "date", StringComparison.OrdinalIgnoreCase)
            ? CustomRequestTypes.CustomDate
            : CustomRequestTypes.CatalogRequest;

        Input.RequestedItems = CatalogProducts.Select(p => new RequestedItemInput
        {
            ProductId = p.Id,
            Quantity = ProductId == p.Id ? Math.Max(1, p.MinimumQuantity) : 0
        }).ToList();

        if (SignedIn)
        {
            if (string.IsNullOrWhiteSpace(Input.Email))
            {
                Input.Email = User.FindFirstValue(ClaimTypes.Email) ?? User.Identity?.Name ?? string.Empty;
            }
            string? userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!string.IsNullOrWhiteSpace(userId) && string.IsNullOrWhiteSpace(Input.Name))
            {
                Input.Name = await db.CustomerProfiles.AsNoTracking()
                    .Where(p => p.UserId == userId)
                    .Select(p => p.FullName)
                    .FirstOrDefaultAsync() ?? string.Empty;
            }
        }
    }

    public class RequestedItemInput
    {
        public int ProductId { get; set; }

        [Range(0, 500)]
        public int Quantity { get; set; }
    }

    public class RequestInput
    {
        [StringLength(32)]
        public string? RequestType { get; set; }

        public int? TargetPickupDayId { get; set; }

        [Required]
        [StringLength(200)]
        public string Name { get; set; } = string.Empty;

        [Required]
        [FullEmail]
        [StringLength(254)]
        public string Email { get; set; } = string.Empty;

        [Display(Name = "Email me when ordering opens")]
        public bool EmailWhenOpen { get; set; }

        [Display(Name = "Requested pickup date")]
        public DateOnly? ApproximateDate { get; set; }

        [StringLength(5000)]
        public string? Description { get; set; }

        /// <summary>How many of the bake they describe. Only asked when a private pickup date has a smallest order.</summary>
        [Range(0, 500, ErrorMessage = "Enter a number from 0 to 500.")]
        public int? CustomQuantity { get; set; }

        public List<RequestedItemInput> RequestedItems { get; set; } = [];

        [Display(Name = "Inspiration photos")]
        public List<IFormFile> Photos { get; set; } = [];
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!SignedIn)
        {
            return RedirectToPage("/Account/Login", new { area = "Identity", returnUrl = ReturnUrl });
        }

        await LoadContextAsync();

        Dictionary<int, Product> catalogById = CatalogProducts.ToDictionary(p => p.Id);
        List<(Product Product, int Qty)> pickedItems = (Input.RequestedItems ?? [])
            .Where(i => i.Quantity > 0 && catalogById.ContainsKey(i.ProductId))
            .Select(i => (catalogById[i.ProductId], i.Quantity))
            .ToList();

        string trimmedDescription = Input.Description?.Trim() ?? string.Empty;

        bool explicitLegacyCustomBake =
            string.Equals(Input.RequestType, CustomRequestTypes.CustomBake, StringComparison.OrdinalIgnoreCase) ||
            (string.IsNullOrWhiteSpace(Input.RequestType) && pickedItems.Count == 0 && !string.IsNullOrWhiteSpace(trimmedDescription) && !string.Equals(Reason, "catalog", StringComparison.OrdinalIgnoreCase) && !string.Equals(Reason, "next-order", StringComparison.OrdinalIgnoreCase));

        bool isCustomDate =
            string.Equals(Input.RequestType, CustomRequestTypes.CustomDate, StringComparison.OrdinalIgnoreCase) ||
            (string.IsNullOrWhiteSpace(Input.RequestType) && string.Equals(Reason, "date", StringComparison.OrdinalIgnoreCase));

        string resolvedType = isCustomDate
            ? CustomRequestTypes.CustomDate
            : explicitLegacyCustomBake
                ? CustomRequestTypes.CustomBake
                : CustomRequestTypes.CatalogRequest;
        Input.RequestType = resolvedType;

        // A private pickup date follows the same rules as any order. Less than that is something to ask for in words.
        foreach ((Product product, int quantity) in pickedItems)
        {
            if (resolvedType == CustomRequestTypes.CustomDate && quantity < product.MinimumQuantity)
            {
                ModelState.AddModelError("Input.RequestedItems", $"The smallest order of {product.Name} is {product.MinimumQuantity}, so {quantity} doesn't work. For fewer, ask in the note instead.");
            }
            else if (CartLimits.RoundDown(quantity, product.QuantityStep) != quantity)
            {
                ModelState.AddModelError("Input.RequestedItems", $"{product.Name} is sold in sets of {product.QuantityStep}, so {quantity} doesn't work. For another amount, ask in the note instead.");
            }
        }

        if (resolvedType == CustomRequestTypes.CatalogRequest)
        {
            if (pickedItems.Count == 0 && string.IsNullOrWhiteSpace(trimmedDescription))
            {
                ModelState.AddModelError(
                    "Input.Description",
                    NothingAsked);
            }

            if (!ModelState.IsValid)
            {
                return Page();
            }

            int? validTargetId = null;
            PickupDaySnapshot? targetPickup = null;
            if (Input.TargetPickupDayId is { } tid)
            {
                targetPickup = OpenUpcomingPickups.FirstOrDefault(p => p.PickupDay.Id == tid);
                validTargetId = targetPickup?.PickupDay.Id;
            }

            DateTimeOffset now = clock.GetUtcNow();
            string? customerId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            var tally = new NextOrderRequest
            {
                CustomerId = customerId,
                Name = Input.Name.Trim(),
                Email = Input.Email.Trim(),
                TargetPickupDayId = validTargetId,
                CustomBakeNotes = string.IsNullOrWhiteSpace(trimmedDescription) ? null : trimmedDescription,
                CreatedAt = now,
                Items = pickedItems.Select(x => new NextOrderRequestItem
                {
                    ProductId = x.Product.Id,
                    Quantity = x.Qty
                }).ToList()
            };
            if (pickedItems.Count > 0)
            {
                db.NextOrderRequests.Add(tally);
            }

            // A typed idea needs an answer, so it also becomes a request the owner can price or reply to.
            CustomRequest? linkedCustom = null;
            if (!string.IsNullOrWhiteSpace(trimmedDescription))
            {
                linkedCustom = new CustomRequest
                {
                    CustomerId = customerId,
                    Name = Input.Name.Trim(),
                    Email = Input.Email.Trim(),
                    ApproximateDate = targetPickup?.PickupDay.Date,
                    TargetPickupDayId = validTargetId,
                    Description = pickedItems.Count > 0
                        ? $"Requested for {(targetPickup is null ? "the next" : targetPickup.PickupDay.Date.ToString("MMM d", CultureInfo.InvariantCulture))} pickup:\n" +
                          string.Join("\n", pickedItems.Select(x => $"- {x.Qty} x {x.Product.Name}")) +
                          $"\n\nCustom bake note:\n{trimmedDescription}"
                        : trimmedDescription,
                    RequestType = CustomRequestTypes.CustomBake,
                    Status = CustomRequestStatuses.New,
                    CreatedAt = now
                };
                db.CustomRequests.Add(linkedCustom);
            }

            await db.SaveChangesAsync();

            if (Input.EmailWhenOpen)
            {
                if (!await signups.AddAsync(tally.Email, customerId, Url))
                {
                    TempData.Success(AlertSignups.CheckEmail);
                }
            }

            if (linkedCustom is not null)
            {
                return await SentAsync(linkedCustom);
            }

            return RedirectToPage("/CustomRequestSent", new { mode = "tally" });
        }

        int customQuantity = PrivateMinimum > 1 && resolvedType == CustomRequestTypes.CustomDate ? Math.Max(0, Input.CustomQuantity ?? 0) : 0;

        // CustomDate (free-flowing private pickup date with optional service fee) OR backwards-compatible CustomBake POST
        if (pickedItems.Count == 0 && string.IsNullOrWhiteSpace(trimmedDescription))
        {
            ModelState.AddModelError("Input.Description", NothingAsked);
        }

        if (resolvedType == CustomRequestTypes.CustomDate)
        {
            if (Input.ApproximateDate is null)
            {
                ModelState.AddModelError("Input.ApproximateDate", "Choose the pickup date you'd like.");
            }
            else if (Input.ApproximateDate < calendar.Today)
            {
                ModelState.AddModelError("Input.ApproximateDate", "Choose a pickup date that hasn't passed.");
            }

            int total = pickedItems.Sum(i => i.Qty) + customQuantity;
            if (customQuantity > 0 && trimmedDescription.Length == 0)
            {
                ModelState.AddModelError("Input.Description", "Describe the custom bake you'd like.");
            }
            else if (PrivateMinimum > 1 && total < PrivateMinimum && (total > 0 || trimmedDescription.Length > 0))
            {
                ModelState.AddModelError(
                    "Input.CustomQuantity",
                    $"A private pickup needs at least {PrivateMinimum} bakes in all. You have {total}." +
                    (trimmedDescription.Length > 0 && customQuantity == 0 ? " If you'd like a custom bake, say how many." : string.Empty));
            }
        }

        var uploads = Input.Photos.Where(f => f.Length > 0).ToList();
        if (uploads.Count > MaxPhotos)
        {
            ModelState.AddModelError("Input.Photos", $"Attach up to {MaxPhotos} photos.");
        }

        if (!ModelState.IsValid)
        {
            if (uploads.Count > 0)
            {
                ModelState.AddModelError("Input.Photos", ChooseAgain); // a browser never sends the same files twice by itself
            }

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

                ModelState.AddModelError("Input.Photos", $"{upload.FileName}: {ex.Message} {(uploads.Count > 1 ? ChooseAgain : string.Empty)}".TrimEnd());
                return Page();
            }
        }

        string finalDescription = trimmedDescription;
        if (pickedItems.Count > 0 || customQuantity > 0)
        {
            List<string> asked = pickedItems.Select(x => $"- {x.Qty} x {x.Product.Name}").ToList();
            if (customQuantity > 0)
            {
                asked.Add($"- {customQuantity} x {CustomBakeLine}");
            }

            string summaryBlock = BakesHeading + string.Join("\n", asked);
            finalDescription = string.IsNullOrWhiteSpace(trimmedDescription)
                ? summaryBlock
                : $"{summaryBlock}{NotesHeading}{trimmedDescription}";
        }

        var request = new CustomRequest
        {
            CustomerId = User.FindFirstValue(ClaimTypes.NameIdentifier),
            Name = Input.Name.Trim(),
            Email = Input.Email.Trim(),
            ApproximateDate = Input.ApproximateDate,
            Description = finalDescription,
            RequestType = resolvedType,
            Status = CustomRequestStatuses.New,
            CreatedAt = clock.GetUtcNow(),
            Images = saved.Select(name => new CustomRequestImage { ImagePath = name, }).ToList(),
            RequestedItems = pickedItems.Select(x => new CustomRequestItem
            {
                ProductId = x.Product.Id,
                Quantity = x.Qty
            }).ToList()
        };

        db.CustomRequests.Add(request);
        await db.SaveChangesAsync();

        return await SentAsync(request);
    }

    /// <summary>
    /// Tells both sides, and gives the customer a link to add to their request. The request is saved by now, so someone who
    /// loses their connection still gets their email.
    /// </summary>
    private async Task<IActionResult> SentAsync(CustomRequest request)
    {
        string ownerUrl = Url.EmailedLink("/Owner/CustomRequests", new { reviewId = request.Id }, site.Value);
        await notifications.SendCustomRequestSubmittedAsync(request.Id, ownerUrl, CancellationToken.None);
        Conversation conversation = (await conversations.AboutRequestAsync(request.Id))!;
        await notifications.SendRequestReceivedAsync(
            request, Url.EmailedLink("/Messages/Thread", new { token = conversation.Token }, site.Value), CancellationToken.None);
        return RedirectToPage("/CustomRequestSent", new { conversation = conversation.Token });
    }

    private async Task LoadContextAsync()
    {
        DateOnly today = calendar.Today;
        PrivateMinimum = await calendar.GetPrivateMinimumAsync();
        CatalogProducts = await db.Products.AsNoTracking()
            .Include(p => p.Images)
            .Where(p => p.IsAvailable && p.ImagePath != null && p.PriceCents > 0)
            .OrderBy(p => p.DisplayOrder ?? int.MaxValue)
            .ThenBy(p => p.Name)
            .ThenBy(p => p.Id)
            .ToListAsync();

        List<PickupDaySnapshot> upcoming = await schedule.GetUpcomingPickupDaysAsync(includeUnpublished: false);
        OpenUpcomingPickups = upcoming.Where(p => !p.IsOrderCutoffPassed).ToList();
    }
}
