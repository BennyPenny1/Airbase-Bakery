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
    public const string RewardsTab = "rewards", CustomersTab = "customers", SetupTab = "setup";
    private const int CustomersShown = 50;

    [BindProperty(SupportsGet = true)]
    public string? Tab { get; set; }

    /// <summary>The reward being changed, or null when adding one.</summary>
    [BindProperty(SupportsGet = true)]
    public int? Edit { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Search { get; set; }

    /// <summary>The customer being looked at.</summary>
    [BindProperty(SupportsGet = true)]
    public string? Who { get; set; }

    public LoyaltyProgram Program { get; private set; } = new();
    public SetupInput Setup { get; private set; } = new();
    public RewardInput Reward { get; private set; } = new();
    public PointsInput Give { get; private set; } = new();

    public List<LoyaltyReward> Rewards { get; private set; } = [];
    public RewardMath Math { get; private set; } = null!;
    public List<Product> Bakes { get; private set; } = [];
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

        [Required(ErrorMessage = "Enter how much you want to give back.")]
        [Range(1, 50, ErrorMessage = "Enter a number from 1 to 50.")]
        public decimal? GiveBackPercent { get; set; }

        [Range(0, 100000, ErrorMessage = "Enter zero or more.")]
        public int? FirstOrderPoints { get; set; }

        [Range(1, 60, ErrorMessage = "Enter 1 to 60 months, or leave it blank.")]
        public int? ExpireAfterMonths { get; set; }

        public bool CountCustomOrders { get; set; }
    }

    public sealed class RewardInput : OfferInput
    {
        [Required(ErrorMessage = "Enter how many points it takes.")]
        [Range(1, 1000000, ErrorMessage = "Enter 1 or more.")]
        public int? Points { get; set; }

        [Range(1, 730, ErrorMessage = "Enter 1 to 730 days, or leave it blank.")]
        public int? GoodForDays { get; set; }

        [Range(1, 1000, ErrorMessage = "Enter 1 or more, or leave it blank.")]
        public int? MaxPerCustomer { get; set; }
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
        Reward.DiscountType = PromoKinds.FreeBake;
        if (Edit is { } id && await db.LoyaltyRewards.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id, cancellationToken) is { } reward)
        {
            Reward.Read(reward);
            Reward.Points = reward.Points;
            Reward.GoodForDays = reward.GoodForDays;
            Reward.MaxPerCustomer = reward.MaxPerCustomer;
        }
        else
        {
            Edit = null;
        }

        return Page();
    }

    /// <summary>The calculator under the reward form, for what is typed right now.</summary>
    public async Task<IActionResult> OnGetWorthAsync([Bind(Prefix = "Reward")] RewardInput reward, CancellationToken cancellationToken)
    {
        LoyaltyProgram program = await loyalty.ProgramAsync(cancellationToken);
        RewardMath math = await RewardMath.LoadAsync(db, cancellationToken);
        ModelState.Clear();
        await reward.CheckAsync(ModelState, "Reward", db);
        if (!ModelState.IsValid)
        {
            return Partial("_RewardWorth", new RewardWorthView(program, math, null, 0));
        }

        var offer = new LoyaltyReward();
        await reward.CopyToAsync(offer, db);
        return Partial("_RewardWorth", new RewardWorthView(program, math, math.Work(offer, Math0(reward.Points), program), Math0(reward.Points), offer.Kind == PromoKinds.Gift));

        static int Math0(int? points) => System.Math.Max(0, points ?? 0);
    }

    /// <summary>What the rules on the Setup tab come down to, for what is typed right now.</summary>
    public async Task<IActionResult> OnGetRateAsync([Bind(Prefix = "Setup")] SetupInput setup, CancellationToken cancellationToken)
    {
        ModelState.Clear();
        return Partial("_PointWorth", new PointWorthView(Typed(setup), await RewardMath.LoadAsync(db, cancellationToken)));
    }

    private static LoyaltyProgram Typed(SetupInput setup) => new()
    {
        PointName = setup.PointName.TrimToNull() ?? "point",
        PointsName = setup.PointsName.TrimToNull() ?? "points",
        PointsPerDollar = System.Math.Clamp(setup.PointsPerDollar ?? 0, 0, 1000),
        GiveBackPercent = System.Math.Clamp(setup.GiveBackPercent ?? 0, 0, 50),
        FirstOrderPoints = System.Math.Clamp(setup.FirstOrderPoints ?? 0, 0, 100000)
    };

    public async Task<IActionResult> OnPostSetupAsync([Bind(Prefix = "Setup")] SetupInput setup, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            Tab = SetupTab;
            await LoadAsync(cancellationToken);
            Setup = setup;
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
        program.GiveBackPercent = setup.GiveBackPercent!.Value;
        program.FirstOrderPoints = setup.FirstOrderPoints ?? 0;
        program.ExpireAfterMonths = setup.ExpireAfterMonths;
        program.CountCustomOrders = setup.CountCustomOrders;
        await db.SaveChangesAsync(cancellationToken);
        bool anyRewards = await db.LoyaltyRewards.AnyAsync(r => r.IsActive, cancellationToken);
        TempData.Success(!turnedOn ? "Saved."
            : anyRewards ? $"{program.Name} is on. Customers find it in the menu."
            : $"{program.Name} is on. Add a reward next, so there is something to save up for.");
        return RedirectToPage(new { tab = turnedOn && !anyRewards ? RewardsTab : SetupTab });
    }

    public async Task<IActionResult> OnPostRewardAsync([Bind(Prefix = "Reward")] RewardInput reward, CancellationToken cancellationToken)
    {
        LoyaltyReward? saved = Edit is { } id ? await db.LoyaltyRewards.SingleOrDefaultAsync(r => r.Id == id, cancellationToken) : new LoyaltyReward();
        if (saved is null)
        {
            return NotFound();
        }

        await reward.CheckAsync(ModelState, "Reward", db);
        if (!ModelState.IsValid)
        {
            Tab = RewardsTab;
            await LoadAsync(cancellationToken);
            Reward = reward;
            return Page();
        }

        await reward.CopyToAsync(saved, db);
        saved.Points = reward.Points!.Value;
        saved.GoodForDays = reward.GoodForDays;
        saved.MaxPerCustomer = reward.MaxPerCustomer;
        if (saved.Id == 0)
        {
            db.LoyaltyRewards.Add(saved);
        }

        await db.SaveChangesAsync(cancellationToken);
        TempData.Success($"{saved.DisplayName} saved.{(Edit is null ? null : " Customers who already have it keep what they got.")}");
        return RedirectToPage(new { tab = RewardsTab, edit = (int?)null });
    }

    /// <summary>A few rewards to start from, priced for what the owner wants to give back.</summary>
    public async Task<IActionResult> OnPostStarterAsync(CancellationToken cancellationToken)
    {
        if (!await db.LoyaltyRewards.AnyAsync(cancellationToken))
        {
            LoyaltyProgram program = await loyalty.ProgramAsync(cancellationToken);
            RewardMath math = await RewardMath.LoadAsync(db, cancellationToken);
            if (math.Bakes.Count == 0)
            {
                TempData.Error("Put a bake with a price on sale first, so I can work out what these should cost.");
                return RedirectToPage(new { tab = RewardsTab });
            }

            foreach (LoyaltyReward reward in new[]
                     {
                         new LoyaltyReward { PercentOff = 10 },
                         new LoyaltyReward { FreeQuantity = 1, Title = "A free roll" },
                         new LoyaltyReward { FreeQuantity = 2, Title = "Two free rolls" }
                     })
            {
                reward.Points = System.Math.Max(1, math.Work(reward, 1, program).SuggestedPoints);
                db.LoyaltyRewards.Add(reward);
            }

            await db.SaveChangesAsync(cancellationToken);
            TempData.Success("Three rewards added. Change or delete any of them.");
        }

        return RedirectToPage(new { tab = RewardsTab });
    }

    public async Task<IActionResult> OnPostToggleAsync(int id, CancellationToken cancellationToken)
    {
        if (await db.LoyaltyRewards.SingleOrDefaultAsync(r => r.Id == id, cancellationToken) is { } reward)
        {
            reward.IsActive = !reward.IsActive;
            await db.SaveChangesAsync(cancellationToken);
            TempData.Success(reward.IsActive ? $"{reward.DisplayName} is back." : $"{reward.DisplayName} is hidden. Customers who already have it can still use it.");
        }

        return RedirectToPage(new { tab = RewardsTab });
    }

    public async Task<IActionResult> OnPostDeleteAsync(int id, CancellationToken cancellationToken)
    {
        if (await db.LoyaltyRewards.SingleOrDefaultAsync(r => r.Id == id, cancellationToken) is { } reward)
        {
            db.LoyaltyRewards.Remove(reward);
            await db.SaveChangesAsync(cancellationToken);
            TempData.Success($"{reward.DisplayName} deleted. Customers who already have it can still use it.");
        }

        return RedirectToPage(new { tab = RewardsTab });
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
        Tab = Tab is CustomersTab or SetupTab ? Tab : RewardsTab;
        Program = await loyalty.ProgramAsync(cancellationToken);
        Setup = new SetupInput
        {
            IsOn = Program.IsOn,
            Name = Program.Name,
            PointName = Program.PointName,
            PointsName = Program.PointsName,
            PointsPerDollar = Program.PointsPerDollar,
            GiveBackPercent = Program.GiveBackPercent,
            FirstOrderPoints = Program.FirstOrderPoints == 0 ? null : Program.FirstOrderPoints,
            ExpireAfterMonths = Program.ExpireAfterMonths,
            CountCustomOrders = Program.CountCustomOrders
        };
        Rewards = await db.LoyaltyRewards.AsNoTracking().OrderBy(r => r.Points).ThenBy(r => r.Id).ToListAsync(cancellationToken);
        Math = await RewardMath.LoadAsync(db, cancellationToken);
        Bakes = await db.Products.AsNoTracking().OrderBy(p => p.Name).ToListAsync(cancellationToken);
        PastOrders = await loyalty.UncountedOrdersAsync(cancellationToken);

        Dictionary<string, LoyaltyBalance> balances = (await db.LoyaltyEntries.AsNoTracking().ToListAsync(cancellationToken))
            .GroupBy(e => e.UserId)
            .ToDictionary(g => g.Key, g => LoyaltyBalance.Of(g, Program.ExpireAfterMonths, calendar.Today));
        List<Order> used = await db.Orders.AsNoTracking().Include(o => o.Items)
            .Where(o => o.IsReward && o.PaymentStatus == PaymentStatuses.Paid).ToListAsync(cancellationToken);
        List<Order> counted = await db.Orders.AsNoTracking().Include(o => o.Items)
            .Where(o => o.PaymentStatus == PaymentStatuses.Paid && db.LoyaltyEntries.Any(e => e.OrderId == o.Id)).ToListAsync(cancellationToken);
        Now = new Totals(
            balances.Values.Count(b => b.Ready + b.Coming > 0),
            balances.Values.Sum(b => (long)b.Ready + b.Coming),
            used.Count,
            used.Sum(o => o.PromoCostCents),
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

/// <param name="Worth">Null while the form isn't filled in enough to say.</param>
public sealed record RewardWorthView(LoyaltyProgram Program, RewardMath Math, RewardWorth? Worth, int Points, bool IsGift = false);

public sealed record PointWorthView(LoyaltyProgram Program, RewardMath Math);
