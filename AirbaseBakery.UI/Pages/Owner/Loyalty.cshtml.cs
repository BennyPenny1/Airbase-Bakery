using System.ComponentModel.DataAnnotations;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages.Owner;

/// <summary>Everything about the loyalty program: its rewards, its rules and everyone's points.</summary>
public class LoyaltyModel(StoreDbContext db, Loyalty loyalty, StoreCalendar calendar, TimeProvider clock) : PageModel
{
    public const string CustomersTab = "customers", SetupTab = "setup";
    private const int CustomersShown = 50;

    [BindProperty(SupportsGet = true)]
    public string? Tab { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Search { get; set; }

    /// <summary>The customer being looked at.</summary>
    [BindProperty(SupportsGet = true)]
    public string? Who { get; set; }

    public LoyaltyProgram Program { get; private set; } = new();
    public SetupInput Setup { get; private set; } = new();
    public PointsInput Give { get; private set; } = new();

    public LoyaltyExample? Example { get; private set; }
    public List<Member> Members { get; private set; } = [];
    public int MembersFound { get; private set; }
    public Member? Chosen { get; private set; }
    public List<LoyaltyEntry> History { get; private set; } = [];
    public List<PromoCode> Unused { get; private set; } = [];
    public Totals Now { get; private set; } = new(0, 0, 0, 0, 0);

    /// <summary>Paid orders from before the program that haven't given points.</summary>
    public int PastOrders { get; private set; }

    public sealed record Member(string Id, string? Name, string Email, LoyaltyBalance Balance);

    /// <param name="Members">Customers with points.</param>
    /// <param name="Points">Points nobody has spent yet.</param>
    /// <param name="Used">Orders with a reward on them.</param>
    /// <param name="CostCents">What those rewards cost.</param>
    /// <param name="SalesCents">What orders that gave points brought in.</param>
    public sealed record Totals(int Members, long Points, int Used, long CostCents, long SalesCents);

    public sealed class SetupInput
    {
        public bool IsOn { get; set; }

        [Required(ErrorMessage = "Give the program a name.")]
        [StringLength(60, ErrorMessage = "Keep the name to 60 characters or fewer.")]
        public string Name { get; set; } = string.Empty;

        [Required(ErrorMessage = "Say what one point is called.")]
        [StringLength(30, ErrorMessage = "Keep it to 30 characters or fewer.")]
        public string PointName { get; set; } = string.Empty;

        [Required(ErrorMessage = "Say what several points are called.")]
        [StringLength(30, ErrorMessage = "Keep it to 30 characters or fewer.")]
        public string PointsName { get; set; } = string.Empty;

        [Required(ErrorMessage = "Enter how many points $1 earns.")]
        [Range(1, 1000, ErrorMessage = "Enter a number from 1 to 1,000.")]
        public int? PointsPerDollar { get; set; }

        [Required(ErrorMessage = "Enter how many points a free roll takes.")]
        [Range(1, 1000000, ErrorMessage = "Enter 1 or more.")]
        public int? RewardPoints { get; set; }

        [Range(0, 100000, ErrorMessage = "Enter zero or more.")]
        public int? FirstOrderPoints { get; set; }

        [Range(1, 60, ErrorMessage = "Enter 1 to 60 months, or leave it blank.")]
        public int? ExpireAfterMonths { get; set; }

        public bool CountCustomOrders { get; set; }
    }

    public sealed class PointsInput
    {
        [Required(ErrorMessage = "Enter how many points.")]
        [Range(-1000000, 1000000, ErrorMessage = "That's too many.")]
        public int? Points { get; set; }

        [Required(ErrorMessage = "Say what it's for. The customer sees this.")]
        [StringLength(200, ErrorMessage = "Keep it to 200 characters or fewer.")]
        public string Note { get; set; } = string.Empty;
    }

    public async Task<IActionResult> OnGetAsync(CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken);
        return Page();
    }

    /// <summary>The example under the form, for what is typed right now.</summary>
    public async Task<IActionResult> OnGetExampleAsync([Bind(Prefix = "Setup")] SetupInput setup, CancellationToken cancellationToken)
    {
        ModelState.Clear();
        return Partial("_LoyaltyExample", await ExampleAsync(setup, cancellationToken));
    }

    /// <summary>Null while the numbers aren't filled in.</summary>
    private async Task<LoyaltyExample?> ExampleAsync(SetupInput setup, CancellationToken cancellationToken)
    {
        if (setup is not { PointsPerDollar: >= 1 and <= 1000, RewardPoints: >= 1 and <= 1000000 })
        {
            return null;
        }

        var program = new LoyaltyProgram { PointName = setup.PointName.TrimToNull() ?? "point", PointsName = setup.PointsName.TrimToNull() ?? "points" };
        return new LoyaltyExample(program, setup.RewardPoints.Value, await RewardMath.LoadAsync(db, setup.RewardPoints.Value, setup.PointsPerDollar.Value, cancellationToken));
    }

    public async Task<IActionResult> OnPostSetupAsync([Bind(Prefix = "Setup")] SetupInput setup, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            Tab = SetupTab;
            await LoadAsync(cancellationToken);
            Setup = setup;
            Example = await ExampleAsync(setup, cancellationToken);
            return Page();
        }

        LoyaltyProgram? program = await db.LoyaltyPrograms.OrderBy(p => p.Id).FirstOrDefaultAsync(cancellationToken);
        if (program is null)
        {
            db.LoyaltyPrograms.Add(program = new LoyaltyProgram());
        }

        bool turnedOn = setup.IsOn && !program.IsOn;
        program.IsOn = setup.IsOn;
        program.StartedAt ??= setup.IsOn ? clock.GetUtcNow() : null;
        program.Name = setup.Name.Trim();
        program.PointName = setup.PointName.Trim();
        program.PointsName = setup.PointsName.Trim();
        program.PointsPerDollar = setup.PointsPerDollar!.Value;
        program.FirstOrderPoints = setup.FirstOrderPoints ?? 0;
        program.ExpireAfterMonths = setup.ExpireAfterMonths;
        program.CountCustomOrders = setup.CountCustomOrders;
        await SaveRewardAsync(setup.RewardPoints!.Value, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        TempData.Success(turnedOn ? $"{program.Name} is on. Customers find it in the menu." : "Saved.");
        return RedirectToPage(new { tab = SetupTab });
    }

    /// <summary>There is one reward, a free roll. Anyone who already took a different one can still use it.</summary>
    private async Task SaveRewardAsync(int points, CancellationToken cancellationToken)
    {
        List<LoyaltyReward> saved = await db.LoyaltyRewards.ToListAsync(cancellationToken);
        LoyaltyReward? roll = saved.FirstOrDefault(r => r is { Kind: PromoKinds.FreeBake, FreeQuantity: 1, BakeIds.Count: 0, MinimumCents: null, IsActive: true });
        if (roll is null)
        {
            db.LoyaltyRewards.Add(roll = new LoyaltyReward { FreeQuantity = 1, Title = LoyaltyReward.FreeRoll });
        }

        roll.Points = points;
        db.LoyaltyRewards.RemoveRange(saved.Where(r => r != roll));
    }

    public async Task<IActionResult> OnPostGiveAsync([Bind(Prefix = "Give")] PointsInput give, CancellationToken cancellationToken)
    {
        if (Who is null || await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == Who, cancellationToken) is not { } customer)
        {
            return NotFound();
        }

        if (give.Points == 0)
        {
            ModelState.AddModelError("Give.Points", "Enter how many points.");
        }

        else if (give.Points < 0 && await loyalty.BalanceAsync(customer.Id, cancellationToken) is var has && -(long)give.Points.Value > has.Ready)
        {
            ModelState.AddModelError("Give.Points", $"They have {has.Ready:N0}. You can't take more than that.");
        }

        if (!ModelState.IsValid)
        {
            Tab = CustomersTab;
            await LoadAsync(cancellationToken);
            Give = give;
            return Page();
        }

        await loyalty.GiveAsync(customer.Id, give.Points!.Value, give.Note.Trim(), cancellationToken);
        LoyaltyProgram program = await loyalty.ProgramAsync(cancellationToken);
        TempData.Success($"{(give.Points > 0 ? "Gave" : "Took")} {program.Points(System.Math.Abs(give.Points.Value))} {(give.Points > 0 ? "to" : "from")} {customer.Email}.");
        return RedirectToPage(new { tab = CustomersTab, who = customer.Id });
    }

    public async Task<IActionResult> OnPostPastAsync(CancellationToken cancellationToken)
    {
        int counted = await loyalty.CountPastOrdersAsync(cancellationToken);
        TempData.Success(counted == 0 ? "There were no earlier orders to count." : $"{counted} earlier order{(counted == 1 ? "" : "s")} counted.");
        return RedirectToPage(new { tab = SetupTab });
    }

    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        Tab = Tab == CustomersTab ? Tab : SetupTab;
        Program = await loyalty.ProgramAsync(cancellationToken);
        LoyaltyReward? reward = await db.LoyaltyRewards.AsNoTracking().OrderBy(r => r.Points).ThenBy(r => r.Id).FirstOrDefaultAsync(cancellationToken);
        Setup = new SetupInput
        {
            IsOn = Program.IsOn,
            Name = Program.Name,
            PointName = Program.PointName,
            PointsName = Program.PointsName,
            PointsPerDollar = Program.PointsPerDollar,
            RewardPoints = reward?.Points ?? LoyaltyReward.UsualPoints,
            FirstOrderPoints = Program.FirstOrderPoints == 0 ? null : Program.FirstOrderPoints,
            ExpireAfterMonths = Program.ExpireAfterMonths,
            CountCustomOrders = Program.CountCustomOrders
        };
        Example = await ExampleAsync(Setup, cancellationToken);
        PastOrders = await loyalty.UncountedOrdersAsync(cancellationToken);

        Dictionary<string, LoyaltyBalance> balances = (await db.LoyaltyEntries.AsNoTracking().ToListAsync(cancellationToken))
            .GroupBy(e => e.UserId)
            .ToDictionary(g => g.Key, g => LoyaltyBalance.Of(g, Program.ExpireAfterMonths, calendar.Today));
        List<Order> used = await db.Orders.AsNoTracking().Include(o => o.Items)
            .Where(o => o.IsReward && o.PaymentStatus == PaymentStatuses.Paid).ToListAsync(cancellationToken);
        List<Order> counted = await db.Orders.AsNoTracking().Include(o => o.Items)
            .Where(o => o.PaymentStatus == PaymentStatuses.Paid && db.LoyaltyEntries.Any(e => e.OrderId == o.Id)).ToListAsync(cancellationToken);
        // A free roll that moved to a cheaper bake cost less than it first took off.
        long changes = (await db.Orders.AsNoTracking().Include(o => o.Items)
            .Where(o => !o.IsCustomOrder && o.PaymentStatus == PaymentStatuses.Paid && o.Items.Any(i => i.IsFee)).ToListAsync(cancellationToken)).Sum(o => o.RewardBackCents);
        // Several free rolls on one order are on one code.
        Dictionary<string, int> together = await db.PromoCodes.AsNoTracking().Where(p => p.RewardId != null && p.BuyQuantity == null && p.FreeQuantity > 1)
            .ToDictionaryAsync(p => p.Code, p => p.FreeQuantity!.Value, cancellationToken);
        Now = new Totals(
            balances.Values.Count(b => b.Ready + b.Coming > 0),
            balances.Values.Sum(b => (long)b.Ready + b.Coming),
            used.Sum(o => o.PromoCode is { } code ? together.GetValueOrDefault(code, 1) : 1),
            used.Sum(o => o.PromoCostCents) - changes,
            counted.Sum(o => o.KeptCents));

        if (Tab == CustomersTab)
        {
            await LoadCustomersAsync(balances, cancellationToken);
        }
    }

    private async Task LoadCustomersAsync(Dictionary<string, LoyaltyBalance> balances, CancellationToken cancellationToken)
    {
        Dictionary<string, string> names = await db.CustomerProfiles.AsNoTracking().ToDictionaryAsync(p => p.UserId, p => p.FullName, cancellationToken);
        List<Member> everyone = (await db.Users.AsNoTracking().Where(u => u.Email != null).Select(u => new { u.Id, u.Email }).ToListAsync(cancellationToken))
            .Select(u => new Member(u.Id, names.GetValueOrDefault(u.Id), u.Email!, balances.GetValueOrDefault(u.Id) ?? LoyaltyBalance.None))
            .ToList();
        string? wanted = Search.TrimToNull();
        List<Member> found = everyone
            .Where(m => wanted is null
                ? balances.ContainsKey(m.Id)
                : m.Email.Contains(wanted, StringComparison.OrdinalIgnoreCase) || m.Name?.Contains(wanted, StringComparison.OrdinalIgnoreCase) == true)
            .OrderByDescending(m => m.Balance.Ready + m.Balance.Coming).ThenBy(m => m.Email)
            .ToList();
        MembersFound = found.Count;
        Members = found.Take(CustomersShown).ToList();
        Chosen = everyone.FirstOrDefault(m => m.Id == Who);
        if (Chosen is not null)
        {
            History = await db.LoyaltyEntries.AsNoTracking().Where(e => e.UserId == Chosen.Id && e.Points != 0)
                .OrderByDescending(e => e.Id).Take(100).ToListAsync(cancellationToken);
            Unused = await loyalty.UnusedAsync(Chosen.Id, cancellationToken);
        }
    }
}

public sealed record LoyaltyExample(LoyaltyProgram Program, int Points, RewardMath Math);
