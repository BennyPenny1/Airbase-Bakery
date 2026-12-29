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

public class ProductEditModel(StoreDbContext db, ImageUploads images, StoreCalendar calendar, Pantry pantry, BakeRecipes recipes, AiHelper ai) : PageModel
{
    public const int MaxPhotos = 12;

    public string PhotoSizeLimit => images.SizeLimit;

    [BindProperty]
    public ProductInput Input { get; set; } = new();

    /// <summary>Photos in slideshow order (saved ones plus any added but not yet saved); the first is the cover.</summary>
    public List<MediaTile> Media { get; private set; } = [];

    /// <summary>
    /// One tile in the gallery sorter. <paramref name="Key"/> is the saved photo's id, or for a photo added with
    /// the form but not saved yet, its stored file name.
    /// </summary>
    public sealed record MediaTile(string Key, string ImagePath, bool IsPending);

    public DateOnly Today => calendar.Today;
    public SeasonCalendar SeasonDates { get; private set; } = SeasonCalendar.Usual;

    public string? ExistingTopDownImagePath { get; private set; }

    /// <summary>True when that is the main photo framed for the circle.</summary>
    public bool ExistingTopDownIsMainPhoto { get; private set; }

    /// <summary>Allergens and the ingredients list can be filled in from the recipe.</summary>
    public bool CanDescribe { get; private set; }

    public RecipeEditorModel Recipe { get; private set; } = null!;

    /// <summary>What the saved recipe costs for one roll. Null when it has no ingredients yet.</summary>
    public RecipeCost? SavedCost { get; private set; }

    public class ProductInput : BakeRecipeInput
    {
        public int? Id { get; set; }

        [Required(ErrorMessage = "Give your bake a name.")]
        [StringLength(200)]
        public string Name { get; set; } = string.Empty;

        public ProductType Type { get; set; }

        [StringLength(4000)]
        public string? Description { get; set; }

        [Required(ErrorMessage = "Enter a price.")]
        [Range(typeof(decimal), "0.50", "100000", ErrorMessage = "Enter a price between $0.50 and $100,000.")]
        [Display(Name = "Price each (USD)")]
        public decimal? Price { get; set; }

        [Display(Name = "Enable rolling / volume pricing")]
        public bool RollingPricingEnabled { get; set; }

        [Display(Name = "Standard price for first")]
        public int? RollingPriceStartQuantity { get; set; }

        [Display(Name = "Each extra one after that (USD)")]
        public decimal? RollingAdditionalPrice { get; set; }

        [Display(Name = "Schedule a sale")]
        public bool SaleEnabled { get; set; }

        [Display(Name = "Sale price each (USD)")]
        public decimal? SalePrice { get; set; }

        [Display(Name = "Sale starts")]
        public DateOnly? SaleStartDate { get; set; }

        [Display(Name = "Sale ends")]
        public DateOnly? SaleEndDate { get; set; }

        [Range(typeof(decimal), "0", "100000")]
        [Display(Name = "Cost to make one (USD, optional)")]
        public decimal? UnitCost { get; set; }

        [Display(Name = "Work it out from the recipe")]
        public bool CostFromRecipe { get; set; }

        /// <summary>Blank when one, or one set, is enough.</summary>
        [Range(0, CartLimits.MaxQuantityPerProduct, ErrorMessage = "The smallest order must be between 1 and 100, or blank.")]
        public int? MinimumQuantity { get; set; }

        /// <summary>Blank when they can buy any amount.</summary>
        [Range(1, CartLimits.MaxQuantityPerProduct, ErrorMessage = "Sets must be between 1 and 100.")]
        public int? QuantityStep { get; set; }

        /// <summary>For private pickups. Blank when it is the usual one.</summary>
        [Range(1, CartLimits.MaxQuantityPerProduct, ErrorMessage = "The smallest order must be between 1 and 100, or blank.")]
        public int? PrivateMinimumQuantity { get; set; }

        /// <summary>For private pickups. Blank when it is the usual one.</summary>
        [Range(1, CartLimits.MaxQuantityPerProduct, ErrorMessage = "Sets must be between 1 and 100.")]
        public int? PrivateQuantityStep { get; set; }

        public OrderAmounts Amounts => new(MinimumQuantity, QuantityStep);
        public OrderAmounts PrivateAmounts => Amounts.ForPrivatePickup(PrivateMinimumQuantity, PrivateQuantityStep);

        [Display(Name = "Archive")]
        public bool IsArchived { get; set; }

        /// <summary>Keys of the seasons ticked; none means all year.</summary>
        public List<string> SeasonKeys { get; set; } = [];

        [Display(Name = "Customer favorite (show on the homepage)")]
        public bool IsFavorite { get; set; }

        [Display(Name = "Top-down photo (1:1 circle)")]
        public IFormFile? TopDownPhoto { get; set; }

        public bool RemoveTopDownPhoto { get; set; }

        /// <summary><see cref="TopDownPhoto"/> is the main photo framed for the circle, not one of its own.</summary>
        public bool TopDownIsMainPhoto { get; set; }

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
            Input.CostFromRecipe = true;
            return await ShowAsync();
        }

        Product? product = await db.Products
            .Include(p => p.Images)
            .Include(p => p.RecipeIngredients)
            .Include(p => p.Parts)
            .Include(p => p.PartLinks)
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == id);
        if (product is null)
        {
            return NotFound();
        }

        Input = new ProductInput
        {
            Id = product.Id, Name = product.Name, Type = product.Type, Description = product.Description, Price = product.PriceCents / 100m,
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
            MinimumQuantity = product.Amounts.HasSmallest ? product.Amounts.Smallest : null, QuantityStep = product.QuantityStep > 1 ? product.QuantityStep : null,
            PrivateMinimumQuantity = product.PrivateMinimumQuantity, PrivateQuantityStep = product.PrivateQuantityStep, IsArchived = product.IsArchived,
            SeasonKeys = product.SeasonKeys,
            IsFavorite = product.IsFavorite
        };
        BakeRecipes.Fill(Input, product);
        ExistingTopDownImagePath = product.TopDownImagePath;
        ExistingTopDownIsMainPhoto = product.TopDownIsMainPhoto;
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

    /// <summary>Says under the boxes what customers can order with those numbers, while they are typed.</summary>
    public IActionResult OnGetAmounts([FromQuery(Name = "Input.MinimumQuantity")] int? smallest, [FromQuery(Name = "Input.QuantityStep")] int? sets) =>
        Content(new OrderAmounts(smallest, sets).InWords());

    /// <summary>The same for private pickups, which start from the usual numbers.</summary>
    public IActionResult OnGetPrivateAmounts(
        [FromQuery(Name = "Input.MinimumQuantity")] int? smallest, [FromQuery(Name = "Input.QuantityStep")] int? sets,
        [FromQuery(Name = "Input.PrivateMinimumQuantity")] int? privateSmallest, [FromQuery(Name = "Input.PrivateQuantityStep")] int? privateSets) =>
        Content(new OrderAmounts(smallest, sets).ForPrivatePickup(privateSmallest, privateSets).InWords());

    private static readonly HashSet<string> ValidatableFields =
    [
        $"{nameof(Input)}.{nameof(ProductInput.Name)}",
        $"{nameof(Input)}.{nameof(ProductInput.Description)}",
        $"{nameof(Input)}.{nameof(ProductInput.Price)}",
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
                    $"Enter between 1 and {CartLimits.MaxQuantityPerProduct - 1} at the full price.");
            }

            if (!Input.RollingAdditionalPrice.HasValue ||
                Input.RollingAdditionalPrice <= 0 ||
                Input.RollingAdditionalPrice > 100000 ||
                Format.Cents(Input.RollingAdditionalPrice.Value) < 1 ||
                Input.Price.HasValue &&
                Input.Price.Value <= 100000 &&
                Input.Price.Value >= 0 &&
                Format.Cents(Input.RollingAdditionalPrice.Value) >=
                Format.Cents(Input.Price.Value))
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
                Format.Cents(Input.SalePrice.Value) < 1 ||
                Input.Price.HasValue &&
                Input.Price.Value <= 100000 &&
                Input.Price.Value >= 0 &&
                Format.Cents(Input.SalePrice.Value) >=
                Format.Cents(Input.Price.Value))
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

        BakeRecipe recipe = await recipes.CheckAsync(Input, ModelState);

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
        product.Type = Input.Type;
        product.Description = Input.Description?.Trim() ?? string.Empty;
        product.PriceCents = Format.Cents(Input.Price!.Value);
        product.RollingPriceStartQuantity = Input.RollingPricingEnabled
            ? Input.RollingPriceStartQuantity
            : null;
        product.RollingAdditionalPriceCents = Input.RollingPricingEnabled
            ? Format.Cents(Input.RollingAdditionalPrice!.Value)
            : null;
        product.SalePriceCents = Input.SaleEnabled
            ? Format.Cents(Input.SalePrice!.Value)
            : null;
        product.SaleStartDate = Input.SaleEnabled ? Input.SaleStartDate : null;
        product.SaleEndDate = Input.SaleEnabled ? Input.SaleEndDate : null;
        int? typedCost = product.CostFromRecipe ? null : product.UnitCostCents;
        product.CostFromRecipe = Input.CostFromRecipe;
        if (!Input.CostFromRecipe)
        {
            product.UnitCostCents = Format.Cents(Input.UnitCost);
        }

        (product.MinimumQuantity, product.QuantityStep) = (Input.Amounts.Smallest, Input.Amounts.Sets);
        (product.PrivateMinimumQuantity, product.PrivateQuantityStep) = (Input.PrivateMinimumQuantity, Input.PrivateQuantityStep);
        bool choseArchive = Input.Id is not null && Input.IsArchived != product.IsArchived;
        List<string> seasonKeys = Seasons.All.Select(s => s.Key).Intersect(Input.SeasonKeys).ToList();
        bool newSeasons = !seasonKeys.SequenceEqual(product.SeasonKeys);
        product.SeasonKeys = seasonKeys;
        product.IsAvailable = !Input.IsArchived;
        product.IsFavorite = Input.IsFavorite;

        bool checkAllergens = recipes.Apply(product, recipe);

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

        string? mainPhoto = ordered.FirstOrDefault()?.ImagePath;
        if (newTopDownPath is not null)
        {
            (product.TopDownImagePath, product.TopDownIsMainPhoto) = (newTopDownPath, Input.TopDownIsMainPhoto);
        }
        else if (Input.RemoveTopDownPhoto || (product.TopDownIsMainPhoto && mainPhoto != product.ImagePath))
        {
            (product.TopDownImagePath, product.TopDownIsMainPhoto) = (null, false); // the circle shows the main photo again
        }

        product.ImagePath = mainPhoto;
        bool wasAvailable = product.IsAvailable;
        bool wokeUp = false;
        if (choseArchive)
        {
            product.SetArchived(!product.IsAvailable, await calendar.GetSeasonsAsync(), Today);
        }
        else if (newSeasons)
        {
            SeasonCalendar seasons = await calendar.GetSeasonsAsync();
            // Its season archived it, and that is no longer a reason.
            wokeUp = product.WasInSeason == false && !product.IsAvailable && (!product.IsSeasonal || seasons.Includes(product, Today));
            product.IsAvailable |= wokeUp;
            product.WasInSeason = null; // as if it were new, so it starts out archived out of season
            product.FollowSeason(seasons, Today);
        }

        bool outOfSeason = wasAvailable && !product.IsAvailable;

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

        await recipes.LearnAsync(recipe);
        // A typed cost stays until the recipe can take its place.
        bool keepsTypedCost = product is { CostFromRecipe: true, UnitCostCents: null } && typedCost is not null;
        if (keepsTypedCost)
        {
            (product.CostFromRecipe, product.UnitCostCents) = (false, typedCost);
            await db.SaveChangesAsync();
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
            var limits = await db.PickupDayItems.Where(i => i.ProductId == product.Id && i.PickupDay.Date >= Today)
                .OrderBy(i => i.PickupDay.Date).Select(i => new { i.PickupDay.Date, i.StockLimit, i.MaxPerOrder }).ToListAsync();
            List<DateOnly> tooFew = limits.Where(l => product.Amounts.Most(l.StockLimit, l.MaxPerOrder) == 0).Select(l => l.Date).ToList();
            TempData.Success($"{product.Name} was saved." +
                (wokeUp ? " It's no longer archived." : string.Empty) +
                (tooFew.Count > 0 ? $" Nobody can buy it on {string.Join(", ", tooFew.Select(Format.ShortDate))}, because its limit there is less than the smallest order." : string.Empty) +
                (outOfSeason ? " It's out of season, so it's archived for now." : string.Empty) +
                (keepsTypedCost ? $" It still costs you {Format.Money(typedCost!.Value)}: the recipe needs all its prices before it can work that out." : string.Empty) +
                (checkAllergens ? " Its ingredients changed, so check its allergens." : string.Empty));
        }

        // Back to the list, where the new or edited bake is visible (redirecting to this page showed a blank form).
        return RedirectToPage("/Owner/Products");
    }

    /// <summary>The page, with what the recipe section needs.</summary>
    private async Task<IActionResult> ShowAsync()
    {
        SeasonDates = await calendar.GetSeasonsAsync();
        Recipe = await recipes.EditorAsync(Input);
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
        ExistingTopDownIsMainPhoto = product?.TopDownIsMainPhoto ?? false;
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