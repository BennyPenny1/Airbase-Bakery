using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages;

/// <summary>The loyalty program for customers: their points, what they can get, and what they have.</summary>
public class RewardsModel(Loyalty loyalty, StoreDbContext db, StoreCalendar calendar, GuestCustomer guest, CartCookie cart) : PageModel
{
    public LoyaltyProgram Program { get; private set; } = new();
    public LoyaltyBalance Balance { get; private set; } = LoyaltyBalance.None;
    public List<LoyaltyReward> Rewards { get; private set; } = [];
    public List<PromoCode> Unused { get; private set; } = [];
    public List<LoyaltyEntry> History { get; private set; } = [];

    /// <summary>Rewards they already had as often as they can.</summary>
    public HashSet<int> UsedUp { get; private set; } = [];
    public List<Product> Bakes { get; private set; } = [];
    public DateOnly Today => calendar.Today;
    public bool SignedIn => guest.AccountId is not null;
    public bool HasCart => cart.Dates.Count > 0;

    /// <summary>The cheapest reward they don't have the points for yet, or the last one they could get.</summary>
    public LoyaltyReward? Next =>
        Open.FirstOrDefault(r => r.Points > Balance.Ready) ?? Open.LastOrDefault();

    /// <summary>What there is to save up for: not what they have already or can't have again.</summary>
    private IEnumerable<LoyaltyReward> Open => Rewards.Where(r => !UsedUp.Contains(r.Id) && (r.Stacks || Unused.All(u => u.RewardId != r.Id)));

    /// <summary>What they have ready, with free rolls counted together, and the last one, which is the one to change back.</summary>
    public IEnumerable<(string Name, PromoCode Last)> Ready =>
        Unused.GroupBy(u => Rewards.FirstOrDefault(r => r.Stacks && r.Matches(u)) is { } reward ? $"reward-{reward.Id}" : u.Code)
            .Select(g => (Rewards.FirstOrDefault(r => r.Stacks && r.Matches(g.First())) is { } reward ? reward.Named(g.Sum(reward.CountIn)) : g.First().DisplayName, g.Last()));

    /// <summary>How far they are, from 0 to 100.</summary>
    public int Percent => Next is { Points: > 0 } next ? (int)Math.Clamp(Balance.Ready * 100L / next.Points, 0, 100) : 0;

    public async Task<IActionResult> OnGetAsync(CancellationToken cancellationToken)
    {
        Program = await loyalty.ProgramAsync(cancellationToken);
        if (guest.AccountId is { } account)
        {
            Unused = await loyalty.UnusedAsync(account, cancellationToken);
        }

        if (!Program.IsOn && Unused.Count == 0)
        {
            return NotFound();
        }

        Rewards = Program.IsOn ? await loyalty.RewardsAsync(cancellationToken) : [];
        Bakes = await db.Products.AsNoTracking().ToListAsync(cancellationToken);
        if (guest.AccountId is { } user)
        {
            Balance = await loyalty.BalanceAsync(user, cancellationToken);
            UsedUp = await loyalty.UsedUpAsync(user, Rewards, cancellationToken);
            History = await db.LoyaltyEntries.AsNoTracking().Where(e => e.UserId == user && e.Points != 0)
                .OrderByDescending(e => e.Id).Take(50).ToListAsync(cancellationToken);
        }

        return Page();
    }

    public async Task<IActionResult> OnPostClaimAsync(int id, CancellationToken cancellationToken)
    {
        if (guest.AccountId is not { } account)
        {
            return Challenge();
        }

        try
        {
            PromoCode reward = await loyalty.ClaimAsync(account, id, cancellationToken);
            TempData.Success($"{reward.DisplayName} is yours. {(HasCart ? "Use it in your cart." : "It waits in your cart for your next order.")}");
        }
        catch (ArgumentException ex)
        {
            TempData.Error(ex.Message);
        }

        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostReturnAsync(int id, CancellationToken cancellationToken)
    {
        if (guest.AccountId is not { } account)
        {
            return Challenge();
        }

        try
        {
            PromoCode reward = await loyalty.ReturnAsync(account, id, cancellationToken);
            TempData.Success($"You have your {(await loyalty.ProgramAsync(cancellationToken)).Points(reward.RewardPoints ?? 0)} back.");
        }
        catch (ArgumentException ex)
        {
            TempData.Error(ex.Message);
        }

        return RedirectToPage();
    }
}
