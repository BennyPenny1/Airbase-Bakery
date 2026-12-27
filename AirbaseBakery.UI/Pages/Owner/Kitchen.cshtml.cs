using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages.Owner;

/// <summary>Recipes to follow while baking, one at a time: everything for a pickup date, or a single bake.</summary>
public class KitchenModel(StoreDbContext db, StoreCalendar calendar, PickupRuns runs, OrderCustomers customers) : PageModel
{
    public const int MaxRolls = 1000;
    public const int NoteLimit = 300;

    /// <summary>The pickup date to bake for, unless it is for one <see cref="Bake"/>.</summary>
    [BindProperty(SupportsGet = true)]
    public DateOnly? Date { get; set; }

    [BindProperty(SupportsGet = true)]
    public int? Bake { get; set; }

    /// <summary>How many of <see cref="Bake"/> to make. As many as its recipe makes when it's missing.</summary>
    [BindProperty(SupportsGet = true)]
    public int? Rolls { get; set; }

    /// <summary>The ticket to open at, such as "part-3".</summary>
    [BindProperty(SupportsGet = true)]
    public string? At { get; set; }

    /// <summary>Null for a single bake, which isn't for a date.</summary>
    public PickupRun? Run { get; private set; }

    public string? BakeName { get; private set; }
    public IReadOnlyList<BakeTicket> Tickets { get; private set; } = [];

    /// <summary>What customers wrote about the bakes a ticket is for, by its key.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<CustomerNotes>> Notes { get; private set; } = new Dictionary<string, IReadOnlyList<CustomerNotes>>();

    /// <summary>What customers wrote about <see cref="Others"/>.</summary>
    public IReadOnlyList<CustomerNotes> OtherNotes { get; private set; } = [];

    /// <summary>Ordered, but not in the catalog, so there is no recipe to show.</summary>
    public IReadOnlyList<string> Others { get; private set; } = [];

    /// <summary>What this device remembers the ticks under. Those of a single bake are gone the next day.</summary>
    public string TicksKey => Bake is null ? Format.Iso(Date!.Value) : $"bake-{Bake}-{Format.Iso(calendar.Today)}";

    public static string AnchorOf(BakeTicket ticket) => $"{(ticket.Kind is null ? "bake" : "part")}-{ticket.SourceId}";

    public async Task<IActionResult> OnGetAsync()
    {
        if (Bake is { } id)
        {
            if (await Recipes().FirstOrDefaultAsync(p => p.Id == id) is not { } bake)
            {
                return NotFound();
            }

            BakeName = bake.Name;
            Rolls = Math.Clamp(Rolls ?? RecipeForm.Rows(RecipeCosts.LinesOf(bake)).Makes, 1, MaxRolls);
            Tickets = BakeTickets.Build([(bake, Rolls.Value)], isKitchen: true);
            return Page();
        }

        if (Date is null)
        {
            return RedirectToPage("/Owner/Planner");
        }

        Run = await runs.LoadAsync(Date, PickupStep.Bake);
        List<Order> orders = await db.Orders.AsNoTracking()
            .Include(o => o.Items)
            .Where(o => o.PickupDate == Date && o.PaymentStatus == PaymentStatuses.Paid)
            .ToListAsync();
        List<OrderItem> items = orders.SelectMany(o => o.Bakes).ToList();
        List<int> ids = items.Select(i => i.ProductId).OfType<int>().Distinct().ToList();
        List<Product> bakes = await Recipes().Where(p => ids.Contains(p.Id)).ToListAsync();
        Tickets = BakeTickets.Build(bakes
            .Select(b => (Bake: b, Rolls: items.Where(i => i.ProductId == b.Id).Sum(i => i.Quantity)))
            .OrderByDescending(b => b.Rolls).ThenBy(b => b.Bake.Name), isKitchen: true);
        Dictionary<int, OrderCustomer> people = await customers.FindAsync(orders);
        Notes = Tickets.ToDictionary(t => t.Key, t =>
        {
            HashSet<int> inIt = t.Kind is null ? [t.SourceId] : bakes.Where(b => t.For.Any(f => f.Bake == b.Name)).Select(b => b.Id).ToHashSet();
            return BakeNotes.Of(orders, people, i => i.ProductId is { } bakeId && inIt.Contains(bakeId));
        });
        OtherNotes = BakeNotes.Of(orders, people, i => bakes.All(b => b.Id != i.ProductId));
        Others = items.Where(i => bakes.All(b => b.Id != i.ProductId))
            .GroupBy(i => i.ProductName.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => $"{g.Sum(i => i.Quantity)} {g.Key}")
            .ToList();
        return Page();
    }

    /// <summary>Adds a note to the recipe, under the ones it has.</summary>
    public async Task<IActionResult> OnPostNoteAsync(bool isPart, int sourceId, string? note)
    {
        note = note?.ReplaceLineEndings(" ").TrimToNull();
        if (note?.Length > NoteLimit)
        {
            note = note[..NoteLimit];
        }

        RecipePart? part = isPart ? await db.RecipeParts.FindAsync(sourceId) : null;
        Product? bake = isPart ? null : await db.Products.FindAsync(sourceId);
        if (part is null && bake is null)
        {
            return NotFound();
        }

        if (note is not null)
        {
            string? notes = RecipeText.Join(part is null ? bake!.RecipeNotes : part.Notes, note, RecipeText.NotesLimit);
            if (notes is null)
            {
                TempData.Error("Not saved: there is no room for more notes. Edit the recipe and remove some first.");
            }
            else if (part is not null)
            {
                part.Notes = notes;
            }
            else
            {
                bake!.RecipeNotes = notes;
            }

            await db.SaveChangesAsync();
        }

        return RedirectToPage(new { date = Date is { } date ? Format.Iso(date) : null, bake = Bake, rolls = Rolls, at = At });
    }

    private IQueryable<Product> Recipes() => db.Products.AsNoTracking()
        .Include(p => p.RecipeIngredients)
        .Include(p => p.Parts).ThenInclude(p => p.Lines)
        .AsSplitQuery();
}
