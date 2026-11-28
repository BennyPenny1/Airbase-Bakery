using System.ComponentModel.DataAnnotations;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Images;
using AirbaseBakery.Core.Models;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace AirbaseBakery.UI.Pages.Owner;

public class ProductEditModel(StoreDbContext db, ImageUploads images) : PageModel
{
    [BindProperty] public ProductInput Input { get; set; } = new() { IsAvailable = true };
    public string? CurrentImage { get; private set; }

    public class ProductInput
    {
        public int? Id { get; set; }
        [Required(ErrorMessage = "Give your bake a name."), StringLength(200)]
        public string Name { get; set; } = "";
        [StringLength(4000)]
        public string? Description { get; set; }
        [Required(ErrorMessage = "Enter a price."), Range(typeof(decimal), "0.50", "100000", ErrorMessage = "Enter a price between $0.50 and $100,000.")]
        [Display(Name = "Price (USD)")]
        public decimal? Price { get; set; }
        [Display(Name = "Show in the shop")]
        public bool IsAvailable { get; set; }
        [Display(Name = "Photo")]
        public IFormFile? Image { get; set; }
    }

    public async Task<IActionResult> OnGetAsync(int? id)
    {
        if (id is null) return Page();
        var product = await db.Products.FindAsync(id);
        if (product is null) return NotFound();
        Input = new ProductInput { Id = product.Id, Name = product.Name, Description = product.Description, Price = product.PriceCents / 100m, IsAvailable = product.IsAvailable };
        CurrentImage = product.ImagePath;
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var product = Input.Id is null ? new Product() : await db.Products.FindAsync(Input.Id);
        if (product is null) return NotFound();
        CurrentImage = product.ImagePath;
        if (!ModelState.IsValid) return Page();

        string? newImage = null;
        if (Input.Image is { Length: > 0 })
        {
            try
            {
                await using var stream = Input.Image.OpenReadStream();
                newImage = await images.SaveAsync(stream, Input.Image.Length);
            }
            catch (InvalidDataException ex)
            {
                ModelState.AddModelError("Input.Image", ex.Message);
                return Page();
            }
        }

        var oldImage = product.ImagePath;
        product.Name = Input.Name.Trim();
        product.Description = Input.Description?.Trim() ?? "";
        product.PriceCents = (int)Math.Round(Input.Price!.Value * 100m, MidpointRounding.AwayFromZero);
        product.IsAvailable = Input.IsAvailable;
        if (newImage is not null) product.ImagePath = newImage;
        if (Input.Id is null) db.Products.Add(product);
        await db.SaveChangesAsync();
        if (newImage is not null && oldImage is not null) await images.DeleteAsync(oldImage);

        TempData.Success(Input.Id is null ? $"{product.Name} was added." : $"{product.Name} was saved.");
        return RedirectToPage("/Owner/Products");
    }
}
