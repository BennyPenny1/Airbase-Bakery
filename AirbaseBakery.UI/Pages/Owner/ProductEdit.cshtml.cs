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

public class ProductEditModel(StoreDbContext db, ImageUploads images, StoreCalendar calendar, Pantry pantry, RecipeReader reader, AiHelper ai) : PageModel
{
    public const int MaxPhotos = 12;

    public string PhotoSizeLimit => images.SizeLimit;

    [BindProperty]
    public ProductInput Input { get; set; } = new() { IsAvailable = true, };

    /// <summary>Photos in slideshow order (saved ones plus any added but not yet saved); the first is the cover.</summary>
    public List<MediaTile> Media { get; private set; } = [];

    /// <summary>
    /// One tile in the gallery sorter. <paramref name="Key"/> is the saved photo's id, or for a photo added with
    /// the form but not saved yet, its stored file name.
    /// </summary>
    public sealed record MediaTile(string Key, string ImagePath, bool IsPending);

    public DateOnly Today => calendar.Today;
    public string? ExistingTopDownImagePath { get; private set; }

    /// <summary>Allergens and the ingredients list can be filled in from the recipe.</summary>
    public bool CanDescribe { get; private set; }

    public RecipeEditorModel Recipe { get; private set; } = null!;

    /// <summary>What the saved recipe costs for one roll. Null when it has no ingredients yet.</summary>
    public RecipeCost? SavedCost { get; private set; }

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

        [Display(Name = "Enable rolling / volume pricing")]
        public bool RollingPricingEnabled { get; set; }

        [Display(Name = "Standard price for first")]
        public int? RollingPriceStartQuantity { get; set; }

        [Display(Name = "Each additional roll after that (USD)")]
        public decimal? RollingAdditionalPrice { get; set; }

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

        [Display(Name = "Work it out from the recipe")]
        public bool CostFromRecipe { get; set; }

        [Required(ErrorMessage = "Enter a minimum order.")]
        [Range(1, CartLimits.MaxQuantityPerProduct, ErrorMessage = "Minimum order must be between 1 and 100 rolls.")]
        [Display(Name = "Minimum order")]
        public int? MinimumQuantity { get; set; } = 1;

        [Display(Name = "Ready to sell")]
        public bool IsAvailable { get; set; }

        /// <summary>Keys of the seasons ticked; none means all year.</summary>
        public List<string> SeasonKeys { get; set; } = [];

        [Display(Name = "Customer favorite (show on the homepage)")]
        public bool IsFavorite { get; set; }

        [Display(Name = "Top-down photo (1:1 circle)")]
        public IFormFile? TopDownPhoto { get; set; }

        public bool RemoveTopDownPhoto { get; set; }

        [StringLength(200)]
        [Display(Name = "Serving size (optional)")]
        public string? ServingSize { get; set; }

        [StringLength(500)]
        [Display(Name = "Allergens")]
        public string? Allergens { get; set; }

        [StringLength(2000)]
        [Display(Name = "Ingredients (optional)")]
        public string? Ingredients { get; set; }

        public int? RecipeMakes { get; set; } = RecipeForm.DefaultMakes;
        public List<RecipeIngredientInput> RecipeIngredients { get; set; } = [];

        /// <summary>Doughs, fillings and icings ticked.</summary>
        public List<int> PartIds { get; set; } = [];

        /// <summary>Those written on this page, saved with the bake.</summary>
        public List<NewPartInput> NewParts { get; set; } = [];

        [Display(Name = "Add photos")]
        public List<IFormFile> NewMedia { get; set; } = [];

        /// <summary>Tile keys (see <see cref="MediaTile"/>) in the order the owner arranged them.</summary>
        public List<string> MediaOrder { get; set; } = [];

        /// <summary>Tile keys ticked for removal.</summary>
        public List<string> RemoveMedia { get; set; } = [];
    }

    public async Task<IActionResult> OnGetAsync(int? id)
    {
        if (id is null)
        {
            return await ShowAsync();
        }

        Product? product = await db.Products
            .Include(p => p.Images)
            .Include(p => p.RecipeIngredients)
            .Include(p => p.Parts)
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == id);
        if (product is null)
        {
            return NotFound();
        }

        (List<RecipeIngredientInput> rows, int makes) = RecipeForm.Rows(product.RecipeIngredients);
        Input = new ProductInput
        {
            Id = product.Id, Name = product.Name, Description = product.Description, Price = product.PriceCents / 100m,
            UnitCost = product.UnitCostCents / 100m,
            CostFromRecipe = product.CostFromRecipe,
            RollingPricingEnabled = product.RollingPriceStartQuantity.HasValue ||
                                    product.RollingAdditionalPriceCents.HasValue,
            RollingPriceStartQuantity = product.RollingPriceStartQuantity,
            RollingAdditionalPrice = product.RollingAdditionalPriceCents / 100m,
            SaleEnabled = product.SalePriceCents.HasValue ||
                          product.SaleStartDate.HasValue ||
                          product.SaleEndDate.HasValue,
            SalePrice = product.SalePriceCents / 100m,
            SaleStartDate = product.SaleStartDate,
            SaleEndDate = product.SaleEndDate,
            MinimumQuantity = product.MinimumQuantity, IsAvailable = product.IsAvailable,
            SeasonKeys = product.SeasonKeys,
            IsFavorite = product.IsFavorite,
            ServingSize = product.ServingSize,
            Allergens = product.Allergens,
            Ingredients = product.Ingredients,
            RecipeIngredients = rows,
            RecipeMakes = makes,
            PartIds = product.Parts.Select(p => p.Id).ToList()
        };
        ExistingTopDownImagePath = product.TopDownImagePath;
        Media = product.Images.OrderBy(i => i.SortOrder)
            .ThenBy(i => i.Id)
            .Select(i => new MediaTile(KeyOf(i), i.ImagePath, false))
            .ToList();
        return await ShowAsync();
    }

    /// <summary>
    /// Stores photos as soon as they are chosen and shows them in the sorter so they can be arranged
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
        return await ShowAsync();
    }

    private static readonly HashSet<string> ValidatableFields =
    [
        $"{nameof(Input)}.{nameof(ProductInput.Name)}",
        $"{nameof(Input)}.{nameof(ProductInput.Description)}",
        $"{nameof(Input)}.{nameof(ProductInput.Price)}",
        $"{nameof(Input)}.{nameof(ProductInput.MinimumQuantity)}",
        $"{nameof(Input)}.{nameof(ProductInput.UnitCost)}"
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

        // Also catches the same form sent twice, or sent again after going back to it.
        string name = Input.Name.TrimToNull() ?? string.Empty;
        if (name.Length > 0 && !string.Equals(name, product.Name, StringComparison.OrdinalIgnoreCase))
        {
            string lowered = name.ToLower();
            if (await db.Products.AnyAsync(p => p.Id != product.Id && p.Name.ToLower() == lowered))
            {
                ModelState.AddModelError("Input.Name", $"{name} is already in your catalog. Use a different name, or go back and edit that one.");
            }
        }

        if (Input.RollingPricingEnabled)
        {
            if (!Input.RollingPriceStartQuantity.HasValue ||
                Input.RollingPriceStartQuantity < 1 ||
                Input.RollingPriceStartQuantity >= CartLimits.MaxQuantityPerProduct)
            {
                ModelState.AddModelError(
                    "Input.RollingPriceStartQuantity",
                    $"Enter between 1 and {CartLimits.MaxQuantityPerProduct - 1} rolls for the standard-price tier.");
            }

            if (!Input.RollingAdditionalPrice.HasValue ||
                Input.RollingAdditionalPrice <= 0 ||
                Input.RollingAdditionalPrice > 100000 ||
                Math.Round(Input.RollingAdditionalPrice.Value * 100m, MidpointRounding.AwayFromZero) < 1 ||
                Input.Price.HasValue &&
                Input.Price.Value <= 100000 &&
                Input.Price.Value >= 0 &&
                Math.Round(Input.RollingAdditionalPrice.Value * 100m, MidpointRounding.AwayFromZero) >=
                Math.Round(Input.Price.Value * 100m, MidpointRounding.AwayFromZero))
            {
                ModelState.AddModelError(
                    "Input.RollingAdditionalPrice",
                    "Enter a positive rolling price below the regular price.");
            }
        }
        else
        {
            ModelState.Remove("Input.RollingPriceStartQuantity");
            ModelState.Remove("Input.RollingAdditionalPrice");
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

        if (Input.CostFromRecipe)
        {
            ModelState.Remove("Input.UnitCost");
        }

        List<ProductIngredient> parsedIngredients = RecipeForm.Check<ProductIngredient>(Input.RecipeIngredients, Input.RecipeMakes, ModelState);
        List<RecipePart> newParts = await CheckNewPartsAsync();

        string? newTopDownPath = null;
        if (Input.TopDownPhoto is { Length: > 0 } topDownUpload)
        {
            try
            {
                newTopDownPath = await images.SaveFramedAsync(topDownUpload, Request.Form.Files, HttpContext.RequestAborted);
            }
            catch (InvalidDataException ex)
            {
                ModelState.AddModelError("Input.TopDownPhoto", ex.Message);
            }
        }

        // Files that did not upload by themselves are still added, at the end. When something else is wrong they
        // stay as new photos, because a browser empties its file boxes.
        List<string>? added = await StoreUploadsAsync(product);
        Input.MediaOrder.AddRange(added ?? []);
        Media = BuildTiles(product);
        if (!ModelState.IsValid || added is null)
        {
            if (newTopDownPath is not null)
            {
                await images.DeleteAsync(newTopDownPath);
                ModelState.AddModelError("Input.TopDownPhoto", "Choose this photo again.");
            }

            return await ShowAsync();
        }

        product.Name = Input.Name.Trim();
        product.Description = Input.Description?.Trim() ?? string.Empty;
        product.PriceCents = (int)Math.Round(Input.Price!.Value * 100m, MidpointRounding.AwayFromZero);
        product.RollingPriceStartQuantity = Input.RollingPricingEnabled
            ? Input.RollingPriceStartQuantity
            : null;
        product.RollingAdditionalPriceCents = Input.RollingPricingEnabled
            ? (int)Math.Round(Input.RollingAdditionalPrice!.Value * 100m, MidpointRounding.AwayFromZero)
            : null;
        product.SalePriceCents = Input.SaleEnabled
            ? (int)Math.Round(Input.SalePrice!.Value * 100m, MidpointRounding.AwayFromZero)
            : null;
        product.SaleStartDate = Input.SaleEnabled ? Input.SaleStartDate : null;
        product.SaleEndDate = Input.SaleEnabled ? Input.SaleEndDate : null;
        product.CostFromRecipe = Input.CostFromRecipe;
        if (!Input.CostFromRecipe)
        {
            product.UnitCostCents = Input.UnitCost is { } cost
                ? (int)Math.Round(cost * 100m, MidpointRounding.AwayFromZero)
                : null;
        }

        product.MinimumQuantity = Input.MinimumQuantity!.Value;
        product.IsAvailable = Input.IsAvailable;
        product.SeasonKeys = Seasons.All.Select(s => s.Key).Intersect(Input.SeasonKeys).ToList();
        product.IsFavorite = Input.IsFavorite;
        product.ServingSize = string.IsNullOrWhiteSpace(Input.ServingSize) ? null : Input.ServingSize.Trim();
        product.Allergens = string.IsNullOrWhiteSpace(Input.Allergens) ? null : Input.Allergens.Trim();
        product.Ingredients = string.IsNullOrWhiteSpace(Input.Ingredients) ? null : Input.Ingredients.Trim();

        if (newTopDownPath is not null || Input.RemoveTopDownPhoto)
        {
            product.TopDownImagePath = newTopDownPath;
        }

        if (product.RecipeIngredients.Count > 0)
        {
            db.ProductIngredients.RemoveRange(product.RecipeIngredients);
            product.RecipeIngredients.Clear();
        }

        foreach (ProductIngredient ingredient in parsedIngredients)
        {
            product.RecipeIngredients.Add(ingredient);
        }

        List<RecipePart> parts = await db.RecipeParts.Where(p => Input.PartIds.Contains(p.Id)).ToListAsync();
        product.Parts.RemoveAll(p => !parts.Contains(p));
        product.Parts.AddRange(parts.Except(product.Parts).ToList());
        product.Parts.AddRange(newParts);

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
            if (newTopDownPath is not null)
            {
                await images.DeleteAsync(newTopDownPath);
                ModelState.AddModelError("Input.TopDownPhoto", "Choose this photo again.");
            }

            return await ShowAsync();
        }

        await pantry.RememberAsync([.. parsedIngredients, .. newParts.SelectMany(p => p.Lines)]);
        if (product.CostFromRecipe)
        {
            await pantry.UpdateCostsAsync();
        }

        // The photo from above is only deleted if it was replaced or removed; this keeps files still in use.
        await images.DeleteUnusedAsync(
            db,
            removedSaved.Select(p => p.ImagePath)
                .Concat(Media.Where(t => t.IsPending && IsRemoved(t.Key)).Select(t => t.ImagePath))
                .Append(ExistingTopDownImagePath));

        if (Input.Id is null)
        {
            TempData[ProductsModel.JustAddedKey] = product.Id; // the list says so, and points it out
        }
        else
        {
            TempData.Success($"{product.Name} was saved.");
        }

        // Back to the list, where the new or edited bake is visible (redirecting to this page showed a blank form).
        return RedirectToPage("/Owner/Products");
    }

    /// <summary>The page, with what the recipe section needs.</summary>
    private async Task<IActionResult> ShowAsync()
    {
        List<RecipePart> parts = await db.RecipeParts.AsNoTracking().OrderBy(p => p.Name).ToListAsync();
        Recipe = new RecipeEditorModel(
            Input.RecipeIngredients, Input.RecipeMakes, await pantry.ListAsync(), await reader.IsOnAsync(),
            new BakePartsModel(parts, Input.PartIds, Input.NewParts));
        CanDescribe = await ai.IsOnAsync();
        Product? saved = Input.Id is null
            ? null
            : await db.Products.AsNoTracking()
                .Include(p => p.RecipeIngredients)
                .Include(p => p.Parts).ThenInclude(p => p.Lines)
                .FirstOrDefaultAsync(p => p.Id == Input.Id);
        if (saved is not null)
        {
            List<RecipeLine> lines = RecipeCosts.LinesOf(saved).ToList();
            SavedCost = lines.Count == 0 ? null : RecipeCosts.PerRoll(lines, await pantry.GetAsync());
            if (Input.CostFromRecipe)
            {
                Input.UnitCost = saved.UnitCostCents / 100m; // its box is off, so nothing was posted
            }
        }

        return Page();
    }

    /// <summary>The new doughs, fillings and icings, ready to save. Says what is wrong with them otherwise.</summary>
    private async Task<List<RecipePart>> CheckNewPartsAsync()
    {
        var parts = new List<RecipePart>();
        if (Input.NewParts.All(p => p.IsEmpty))
        {
            return parts;
        }

        var taken = (await db.RecipeParts.Select(p => p.Name).ToListAsync()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < Input.NewParts.Count; i++)
        {
            NewPartInput input = Input.NewParts[i];
            if (input.IsEmpty)
            {
                continue;
            }

            string prefix = $"Input.NewParts[{i}]";
            string name = input.Name.TrimToNull() ?? string.Empty;
            string? problem = name.Length == 0 ? "Give it a name."
                : name.Length > RecipePart.NameLimit ? $"Name must be {RecipePart.NameLimit} characters or fewer."
                : !taken.Add(name) ? $"You already have {name}. Tick it above, or use a different name."
                : null;
            if (problem is not null)
            {
                ModelState.AddModelError($"{prefix}.Name", problem);
            }

            parts.Add(new RecipePart
            {
                Name = name,
                Kind = RecipePartKinds.All.Contains(input.Kind ?? string.Empty) ? input.Kind! : RecipePartKinds.Dough,
                Lines = RecipeForm.Check<RecipePartIngredient>(input.RecipeIngredients, input.RecipeMakes, ModelState, prefix)
            });
        }

        return parts;
    }

    private async Task<Product?> LoadProductAsync()
    {
        Product? product = Input.Id is null
            ? new Product()
            : await db.Products
                .Include(p => p.Images)
                .Include(p => p.RecipeIngredients)
                .Include(p => p.Parts)
                .FirstOrDefaultAsync(p => p.Id == Input.Id);
        ExistingTopDownImagePath = product?.TopDownImagePath;
        return product;
    }

    /// <summary>Stores <see cref="ProductInput.NewMedia"/>; null (with a model error) if rejected or over the limit.</summary>
    private Task<List<string>?> StoreUploadsAsync(Product product) =>
        PendingPhotos.StoreAsync(
            images,
            Input.NewMedia,
            Request.Form.Files,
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