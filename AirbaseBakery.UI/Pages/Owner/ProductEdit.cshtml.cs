using System.ComponentModel.DataAnnotations;
using System.Text.Encodings.Web;
using AirbaseBakery.Core.Cart;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Images;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages.Owner;

public class ProductEditModel(StoreDbContext db, ImageUploads images, StoreCalendar calendar) : PageModel
{
    public const int MaxPhotos = 12;

    public string PhotoSizeLimit => images.SizeLimit;

    [BindProperty]
    public ProductInput Input { get; set; } = new() { IsAvailable = true, };

    /// <summary>Photos in slideshow order (saved ones plus any added but not yet saved); the first is the cover.</summary>
    public List<MediaTile> Media { get; private set; } = [];

    /// <summary>
    /// One tile in the gallery sorter. <paramref name="Key"/> is the saved photo's id, or for a photo added with
    /// "Add files" but not saved yet, its stored file name.
    /// </summary>
    public sealed record MediaTile(string Key, string ImagePath, bool IsPending);

    public int DefaultNoticeDays { get; private set; }

    public class ProductInput
    {
        public int? Id { get; set; }

        [Required(ErrorMessage = "Give your bake a name.")]
        [StringLength(200)]
        public string Name { get; set; } = string.Empty;

        [StringLength(4000)]
        public string? Description { get; set; }

        [Required(ErrorMessage = "Enter a price.")]
        [Range(typeof(decimal), "0.50", "100000", ErrorMessage = "Enter a price between $0.50 and $100,000.")]
        [Display(Name = "Price per roll (USD)")]
        public decimal? Price { get; set; }

        [Display(Name = "Schedule a sale")]
        public bool SaleEnabled { get; set; }

        [Display(Name = "Sale price per roll (USD)")]
        public decimal? SalePrice { get; set; }

        [Display(Name = "Sale starts")]
        public DateOnly? SaleStartDate { get; set; }

        [Display(Name = "Sale ends")]
        public DateOnly? SaleEndDate { get; set; }

        [Range(typeof(decimal), "0", "100000")]
        [Display(Name = "Cost to make one roll (USD, optional)")]
        public decimal? UnitCost { get; set; }

        [Required(ErrorMessage = "Enter a minimum order.")]
        [Range(1, CartLimits.MaxQuantityPerProduct, ErrorMessage = "Minimum order must be between 1 and 100 rolls.")]
        [Display(Name = "Minimum order")]
        public int? MinimumQuantity { get; set; } = 1;

        [Display(Name = "Show in the shop")]
        public bool IsAvailable { get; set; }

        [Display(Name = "Customer favorite (show on the homepage)")]
        public bool IsFavorite { get; set; }

        [Range(0, 365, ErrorMessage = "Notice must be between 0 and 365 days.")]
        [Display(Name = "Days' notice for this bake")]
        public int? NoticeDaysOverride { get; set; }

        [StringLength(200)]
        [Display(Name = "Serving size (optional)")]
        public string? ServingSize { get; set; }

        [StringLength(500)]
        [Display(Name = "Allergens (optional)")]
        public string? Allergens { get; set; }

        [StringLength(2000)]
        [Display(Name = "Ingredients (optional)")]
        public string? Ingredients { get; set; }

        [Display(Name = "Add photos")]
        public List<IFormFile> NewMedia { get; set; } = [];

        /// <summary>Tile keys (see <see cref="MediaTile"/>) in the order the owner arranged them.</summary>
        public List<string> MediaOrder { get; set; } = [];

        /// <summary>Tile keys ticked for removal.</summary>
        public List<string> RemoveMedia { get; set; } = [];
    }

    public async Task<IActionResult> OnGetAsync(int? id)
    {
        DefaultNoticeDays = await calendar.GetNoticeDaysAsync();
        if (id is null)
        {
            return Page();
        }

        Product? product = await db.Products.Include(p => p.Images).AsNoTracking().FirstOrDefaultAsync(p => p.Id == id);
        if (product is null)
        {
            return NotFound();
        }

        Input = new ProductInput
        {
            Id = product.Id, Name = product.Name, Description = product.Description, Price = product.PriceCents / 100m,
            UnitCost = product.UnitCostCents / 100m,
            SaleEnabled = product.SalePriceCents.HasValue ||
                          product.SaleStartDate.HasValue ||
                          product.SaleEndDate.HasValue,
            SalePrice = product.SalePriceCents / 100m,
            SaleStartDate = product.SaleStartDate,
            SaleEndDate = product.SaleEndDate,
            MinimumQuantity = product.MinimumQuantity, IsAvailable = product.IsAvailable,
            IsFavorite = product.IsFavorite,
            NoticeDaysOverride = product.NoticeDaysOverride,
            ServingSize = product.ServingSize,
            Allergens = product.Allergens,
            Ingredients = product.Ingredients
        };
        Media = product.Images.OrderBy(i => i.SortOrder)
            .ThenBy(i => i.Id)
            .Select(i => new MediaTile(KeyOf(i), i.ImagePath, false))
            .ToList();
        return Page();
    }

    /// <summary>
    /// "Add files": stores the chosen photos straight away and shows them in the sorter so they can be arranged
    /// before saving. Nothing about the bake itself is saved until the owner presses Save.
    /// </summary>
    public async Task<IActionResult> OnPostUploadAsync()
    {
        Product? product = await LoadProductAsync();
        if (product is null)
        {
            return NotFound();
        }

        // The rest of the form may be half filled in; don't complain about it until Save.
        ModelState.Clear();
        if (await StoreUploadsAsync(product) is { } added)
        {
            Input.MediaOrder.AddRange(added);
        }

        Media = BuildTiles(product);
        return Page();
    }

    private static readonly HashSet<string> ValidatableFields =
    [
        $"{nameof(Input)}.{nameof(ProductInput.Name)}",
        $"{nameof(Input)}.{nameof(ProductInput.Description)}",
        $"{nameof(Input)}.{nameof(ProductInput.Price)}",
        $"{nameof(Input)}.{nameof(ProductInput.MinimumQuantity)}",
        $"{nameof(Input)}.{nameof(ProductInput.UnitCost)}",
        $"{nameof(Input)}.{nameof(ProductInput.NoticeDaysOverride)}"
    ];

    /// <summary>
    /// HTMX field validation: htmx names the changed input in the HX-Trigger-Name header, and the posted form
    /// has already been bound and validated, so this just returns that field's first error (or nothing). Save
    /// still validates everything.
    /// </summary>
    public IActionResult OnPostValidateField()
    {
        string field = Request.Headers["HX-Trigger-Name"].ToString();
        if (!ValidatableFields.Contains(field))
        {
            return BadRequest();
        }

        string message = ModelState.TryGetValue(field, out ModelStateEntry? entry)
            ? entry.Errors.FirstOrDefault()?.ErrorMessage ?? string.Empty
            : string.Empty;
        return Content(HtmlEncoder.Default.Encode(message), "text/html");
    }

    public async Task<IActionResult> OnPostAsync()
    {
        Product? product = await LoadProductAsync();
        if (product is null)
        {
            return NotFound();
        }

        if (Input.SaleEnabled)
        {
            if (!Input.SalePrice.HasValue ||
                Input.SalePrice <= 0 ||
                Input.SalePrice > 100000 ||
                Math.Round(Input.SalePrice.Value * 100m, MidpointRounding.AwayFromZero) < 1 ||
                Input.Price.HasValue &&
                Input.Price.Value <= 100000 &&
                Input.Price.Value >= 0 &&
                Math.Round(Input.SalePrice.Value * 100m, MidpointRounding.AwayFromZero) >=
                Math.Round(Input.Price.Value * 100m, MidpointRounding.AwayFromZero))
            {
                ModelState.AddModelError("Input.SalePrice", "Enter a positive sale price below the regular price.");
            }

            if (!Input.SaleStartDate.HasValue)
            {
                ModelState.AddModelError("Input.SaleStartDate", "Enter a sale start date.");
            }

            if (!Input.SaleEndDate.HasValue)
            {
                ModelState.AddModelError("Input.SaleEndDate", "Enter a sale end date.");
            }

            if (Input.SaleStartDate.HasValue && Input.SaleEndDate.HasValue && Input.SaleEndDate < Input.SaleStartDate)
            {
                ModelState.AddModelError("Input.SaleEndDate", "The end date must be on or after the start date.");
            }
        }
        else
        {
            ModelState.Remove("Input.SalePrice");
            ModelState.Remove("Input.SaleStartDate");
            ModelState.Remove("Input.SaleEndDate");
        }

        // Files chosen but not sent with "Add files" are still added, at the end.
        if (!ModelState.IsValid || await StoreUploadsAsync(product) is not { } added)
        {
            Media = BuildTiles(product);
            return Page();
        }

        Input.MediaOrder.AddRange(added);
        Media = BuildTiles(product);

        product.Name = Input.Name.Trim();
        product.Description = Input.Description?.Trim() ?? string.Empty;
        product.PriceCents = (int)Math.Round(Input.Price!.Value * 100m, MidpointRounding.AwayFromZero);
        product.SalePriceCents = Input.SaleEnabled
            ? (int)Math.Round(Input.SalePrice!.Value * 100m, MidpointRounding.AwayFromZero)
            : null;
        product.SaleStartDate = Input.SaleEnabled ? Input.SaleStartDate : null;
        product.SaleEndDate = Input.SaleEnabled ? Input.SaleEndDate : null;
        product.UnitCostCents = Input.UnitCost is { } cost
            ? (int)Math.Round(cost * 100m, MidpointRounding.AwayFromZero)
            : null;
        product.MinimumQuantity = Input.MinimumQuantity!.Value;
        product.IsAvailable = Input.IsAvailable;
        product.IsFavorite = Input.IsFavorite;
        product.NoticeDaysOverride = Input.NoticeDaysOverride;
        product.ServingSize = string.IsNullOrWhiteSpace(Input.ServingSize) ? null : Input.ServingSize.Trim();
        product.Allergens = string.IsNullOrWhiteSpace(Input.Allergens) ? null : Input.Allergens.Trim();
        product.Ingredients = string.IsNullOrWhiteSpace(Input.Ingredients) ? null : Input.Ingredients.Trim();

        // Ticked tiles go; everything else takes the arranged order.
        var removedSaved = product.Images.Where(i => IsRemoved(KeyOf(i))).ToList();
        foreach (ProductImage photo in removedSaved)
        {
            product.Images.Remove(photo);
        }

        var ordered = new List<ProductImage>();
        foreach (MediaTile tile in Media.Where(t => !IsRemoved(t.Key)))
        {
            ProductImage photo = tile.IsPending
                ? new ProductImage { ImagePath = tile.ImagePath, }
                : product.Images.First(i => KeyOf(i) == tile.Key);
            photo.SortOrder = ordered.Count;
            ordered.Add(photo);
            if (tile.IsPending)
            {
                product.Images.Add(photo);
            }
        }

        product.ImagePath = ordered.FirstOrDefault()?.ImagePath;

        if (Input.Id is null)
        {
            db.Products.Add(product);
        }

        if (!await BakeFavorites.SaveAsync(db, product))
        {
            ModelState.AddModelError("Input.IsFavorite", BakeFavorites.LimitMessage);
            return Page();
        }

        IEnumerable<string> discarded = removedSaved.Select(p => p.ImagePath)
            .Concat(Media.Where(t => t.IsPending && IsRemoved(t.Key)).Select(t => t.ImagePath));
        foreach (string name in discarded)
        {
            await images.DeleteAsync(name);
        }

        TempData.Success(Input.Id is null ? $"{product.Name} was added." : $"{product.Name} was saved.");
        // Back to the list, where the new or edited bake is visible (redirecting to this page showed a blank form).
        return RedirectToPage("/Owner/Products");
    }

    private async Task<Product?> LoadProductAsync()
    {
        DefaultNoticeDays = await calendar.GetNoticeDaysAsync();
        return Input.Id is null
            ? new Product()
            : await db.Products.Include(p => p.Images).FirstOrDefaultAsync(p => p.Id == Input.Id);
    }

    /// <summary>Stores <see cref="ProductInput.NewMedia"/>; null (with a model error) if rejected or over the limit.</summary>
    private Task<List<string>?> StoreUploadsAsync(Product product) =>
        PendingPhotos.StoreAsync(
            images,
            Input.NewMedia,
            MaxPhotos - BuildTiles(product).Count(t => !IsRemoved(t.Key)),
            ModelState,
            "Input.NewMedia",
            $"A bake can have up to {MaxPhotos} photos.");

    /// <summary>Saved photos plus pending ones, in the arranged order.</summary>
    private List<MediaTile> BuildTiles(Product product)
    {
        var savedPaths = product.Images.Select(i => i.ImagePath).ToHashSet();
        IEnumerable<MediaTile> saved = product.Images.OrderBy(i => i.SortOrder)
            .ThenBy(i => i.Id)
            .Select(i => new MediaTile(KeyOf(i), i.ImagePath, false));
        IEnumerable<MediaTile> pending = PendingPhotos.PendingKeys(Input.MediaOrder, savedPaths, MaxPhotos)
            .Select(k => new MediaTile(k, k, true));
        return PendingPhotos.Arrange(saved.Concat(pending), t => t.Key, Input.MediaOrder);
    }

    private bool IsRemoved(string key) => Input.RemoveMedia.Contains(key);

    private static string KeyOf(ProductImage photo) => PendingPhotos.KeyOf(photo.Id);
}