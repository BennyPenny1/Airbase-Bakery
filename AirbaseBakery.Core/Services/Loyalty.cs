using System.Data;
using System.Linq.Expressions;
using System.Security.Cryptography;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace AirbaseBakery.Core.Services;

/// <param name="Ready">What they can spend now. Never below zero.</param>
/// <param name="Coming">Points from orders they haven't picked up yet.</param>
/// <param name="ExpiresOn">When the ready points go, unless they order before then.</param>
public sealed record LoyaltyBalance(int Ready, int Coming, DateOnly? ExpiresOn)
{
    public static readonly LoyaltyBalance None = new(0, 0, null);

    /// <summary>Points they spent before the order that earned them was refunded. What they earn next covers these first.</summary>
    public int Owed { get; init; }

    /// <summary>Adds up what someone earned and spent, forgetting points that ran out in a long gap without an order.</summary>
    public static LoyaltyBalance Of(IEnumerable<LoyaltyEntry> entries, int? expireAfterMonths, DateOnly today)
    {
        int total = 0, coming = 0;
        DateOnly? last = null;
        foreach (LoyaltyEntry entry in entries.Where(e => e.Points != 0).OrderBy(e => e.SpendableOn).ThenByDescending(KeepsAlive).ThenBy(e => e.Id))
        {
            if (entry.SpendableOn > today)
            {
                coming += entry.Points;
                continue;
            }

            if (expireAfterMonths is { } months && last?.AddMonths(months) < entry.SpendableOn && total > 0)
            {
                total = 0;
            }

            total += entry.Points;
            if (last is null || KeepsAlive(entry))
            {
                last = entry.SpendableOn;
            }
        }

        DateOnly? expires = expireAfterMonths is { } after && total > 0 ? last?.AddMonths(after) : null;
        return expires < today ? new LoyaltyBalance(0, coming, null) : new LoyaltyBalance(Math.Max(0, total), coming, expires) { Owed = Math.Max(0, -total) };
    }

    /// <summary>Taking a reward and giving it back doesn't keep points from running out.</summary>
    private static bool KeepsAlive(LoyaltyEntry entry) => entry.Points > 0 && (entry.OrderId is not null || entry.Key is null);
}

/// <summary>Points for paid orders, and the rewards they buy. A reward is a promo code only its customer can use, once.</summary>
public sealed class Loyalty(StoreDbContext db, StoreCalendar calendar, TimeProvider clock)
{
    private const string CodePrefix = "TREAT-";

    private LoyaltyProgram? program;

    /// <summary>How the program works now. Someone who never set it up gets the starting values, turned off.</summary>
    public async Task<LoyaltyProgram> ProgramAsync(CancellationToken cancellationToken = default) =>
        program ??= await ProgramAsync(db, cancellationToken);

    private static async Task<LoyaltyProgram> ProgramAsync(StoreDbContext db, CancellationToken cancellationToken) =>
        await db.LoyaltyPrograms.AsNoTracking().OrderBy(p => p.Id).FirstOrDefaultAsync(cancellationToken) ?? new LoyaltyProgram();

    public async Task<LoyaltyBalance> BalanceAsync(string userId, CancellationToken cancellationToken = default) =>
        LoyaltyBalance.Of(
            await db.LoyaltyEntries.AsNoTracking().Where(e => e.UserId == userId).ToListAsync(cancellationToken),
            (await ProgramAsync(cancellationToken)).ExpireAfterMonths,
            calendar.Today);

    public async Task<List<LoyaltyReward>> RewardsAsync(CancellationToken cancellationToken = default) =>
        await db.LoyaltyRewards.AsNoTracking().Where(r => r.IsActive).OrderBy(r => r.Points).ThenBy(r => r.Id).ToListAsync(cancellationToken);

    /// <summary>Rewards this customer took and hasn't used. They keep working when the program is turned off.</summary>
    public async Task<List<PromoCode>> UnusedAsync(string userId, CancellationToken cancellationToken = default)
    {
        return await db.PromoCodes.AsNoTracking().Where(IsUnused(userId)).OrderBy(p => p.Id).ToListAsync(cancellationToken);
    }

    private Expression<Func<PromoCode, bool>> IsUnused(string userId)
    {
        DateOnly today = calendar.Today;
        return p => p.RewardId != null && p.IsActive && p.TimesUsed == 0 && (p.ExpiresOn == null || p.ExpiresOn >= today) &&
                    p.Recipients.Any(r => r.UserId == userId);
    }

    /// <summary>Spends the points and gives back the code for the reward.</summary>
    /// <exception cref="ArgumentException">They can't have it. The message is for the customer.</exception>
    public Task<PromoCode> ClaimAsync(string userId, int rewardId, CancellationToken cancellationToken = default) =>
        OneAtATimeAsync(() => BuyAsync(userId, rewardId, 1, cancellationToken), cancellationToken);

    private async Task<PromoCode> BuyAsync(string userId, int rewardId, int count, CancellationToken cancellationToken)
    {
        LoyaltyProgram rules = await ProgramAsync(cancellationToken);
        LoyaltyReward? reward = await db.LoyaltyRewards.AsNoTracking().FirstOrDefaultAsync(r => r.Id == rewardId && r.IsActive, cancellationToken);
        string? email = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.Email).FirstOrDefaultAsync(cancellationToken);
        if (!rules.IsOn || reward is null || email is null)
        {
            throw new ArgumentException("That reward isn't available any more.");
        }

        if (reward.MaxPerCustomer is { } most && await TimesTakenAsync(userId, reward, cancellationToken) + count > most)
        {
            throw new ArgumentException($"You've already had {reward.DisplayName}.");
        }

        LoyaltyBalance balance = await BalanceAsync(userId, cancellationToken);
        long price = (long)reward.Points * count;
        if (balance.Ready < price)
        {
            throw new ArgumentException($"You need {rules.Points((int)Math.Min(price - balance.Ready, int.MaxValue))} more for {reward.Named(count)}.");
        }

        PromoCode promo = NewCode(reward, count, userId, email);
        promo.RewardPoints = (int)price;
        promo.ExpiresOn = reward.GoodForDays is { } days ? calendar.Today.AddDays(days) : null;
        db.PromoCodes.Add(promo);
        db.LoyaltyEntries.Add(Entry(userId, -(int)price, $"claim:{promo.Code}", reward.Named(count)));
        await db.SaveChangesAsync(cancellationToken);
        return promo;
    }

    private PromoCode NewCode(LoyaltyReward reward, int count, string userId, string email)
    {
        var promo = new PromoCode
        {
            Code = CodePrefix + RandomNumberGenerator.GetString("ABCDEFGHJKMNPQRSTUVWXYZ23456789", 8),
            RewardId = reward.Id,
            MaxUses = 1,
            IsRestrictedToRecipients = true,
            Recipients = [new PromoCodeRecipient { UserId = userId, Email = email }],
            CreatedAt = clock.GetUtcNow()
        };
        reward.PutOn(promo, count);
        return promo;
    }

    /// <summary>
    /// One code for this many of a reward, so an order still has a single offer. It uses the ones they have first and takes points
    /// for the rest. What is left over stays theirs, on a code of its own.
    /// </summary>
    /// <param name="leave">Codes to leave alone, because another order in the cart uses them.</param>
    /// <param name="canSpend">Whether points may be spent, or only what they have already.</param>
    /// <exception cref="ArgumentException">They can't have that many. The message is for the customer.</exception>
    public Task<PromoCode> TakeAsync(
        string userId, int rewardId, int count, IReadOnlyCollection<string>? leave = null, bool canSpend = true, CancellationToken cancellationToken = default) =>
        OneAtATimeAsync(async () =>
        {
            LoyaltyReward reward = await db.LoyaltyRewards.AsNoTracking().FirstOrDefaultAsync(r => r.Id == rewardId && r.IsActive, cancellationToken)
                                   ?? throw new ArgumentException("That reward isn't available any more.");
            count = reward.Stacks ? Math.Clamp(count, 1, 100) : 1;
            // One in an order that is being paid stays as it is.
            List<PromoCode> codes = (await db.PromoCodes.Include(p => p.Recipients).Where(IsUnused(userId))
                    .Where(p => p.RewardId == rewardId && !db.Orders.Any(o =>
                        o.PromoCode == p.Code && o.PaymentStatus != PaymentStatuses.Expired && o.PaymentStatus != PaymentStatuses.Refunded))
                    .OrderBy(p => p.Id).ToListAsync(cancellationToken))
                .Where(p => reward.Matches(p) && leave?.Contains(p.Code) != true).ToList();
            int have = codes.Sum(reward.CountIn);
            if (have < count)
            {
                if (!canSpend)
                {
                    throw new ArgumentException($"You don't have {reward.Named(count)}.");
                }

                codes.Add(await BuyAsync(userId, rewardId, count - have, cancellationToken));
                have = count;
            }

            PromoCode one = codes[0];
            if (!reward.Stacks || codes.Count == 1 && have == count)
            {
                return one;
            }

            int points = codes.Sum(p => p.RewardPoints ?? 0);
            DateOnly? lastDay = codes.Min(p => p.ExpiresOn);
            int share = (int)((long)points * count / have);
            Set(one, count, share);
            db.PromoCodes.RemoveRange(codes.Skip(have > count ? 2 : 1));
            if (have > count)
            {
                PromoCode rest = codes.ElementAtOrDefault(1) ?? NewCode(reward, have - count, userId, one.Recipients[0].Email);
                Set(rest, have - count, points - share);
                if (rest.Id == 0)
                {
                    db.PromoCodes.Add(rest);
                }
            }

            await db.SaveChangesAsync(cancellationToken);
            return one;

            void Set(PromoCode code, int number, int worth)
            {
                reward.PutOn(code, number);
                code.RewardPoints = worth;
                code.ExpiresOn = lastDay;
            }
        }, cancellationToken);

    /// <summary>Changes a reward they haven't used back into points.</summary>
    public Task<PromoCode> ReturnAsync(string userId, int promoId, CancellationToken cancellationToken = default) =>
        OneAtATimeAsync(async () =>
        {
            PromoCode? promo = await db.PromoCodes.SingleOrDefaultAsync(
                p => p.Id == promoId && p.RewardId != null && p.TimesUsed == 0 && p.Recipients.Any(r => r.UserId == userId), cancellationToken);
            if (promo is null || promo.ExpiresOn < calendar.Today ||
                await db.Orders.AnyAsync(
                    o => o.PromoCode == promo.Code && o.PaymentStatus != PaymentStatuses.Expired && o.PaymentStatus != PaymentStatuses.Refunded, cancellationToken))
            {
                throw new ArgumentException("That reward has been used, or is in an order you're paying for right now.");
            }

            LoyaltyEntry back = Entry(userId, promo.RewardPoints ?? 0, $"return:{promo.Code}", $"{promo.DisplayName}, not used");
            LoyaltyProgram rules = await ProgramAsync(cancellationToken);
            List<LoyaltyEntry> after = [.. await db.LoyaltyEntries.AsNoTracking().Where(e => e.UserId == userId).ToListAsync(cancellationToken), back];
            if (LoyaltyBalance.Of(after, rules.ExpireAfterMonths, calendar.Today).Ready == 0 && LoyaltyBalance.Of(after, null, calendar.Today).Ready > 0)
            {
                throw new ArgumentException($"Those {rules.PointsName} would have run out by now, so keep the reward and use that.");
            }

            db.PromoCodes.Remove(promo);
            db.LoyaltyEntries.Add(back);
            await db.SaveChangesAsync(cancellationToken);
            return promo;
        }, cancellationToken);

    /// <summary>How often they took a reward and kept it.</summary>
    public async Task<int> TimesTakenAsync(string userId, LoyaltyReward reward, CancellationToken cancellationToken = default) =>
        (await db.PromoCodes.AsNoTracking().Where(p => p.RewardId == reward.Id && p.Recipients.Any(r => r.UserId == userId)).ToListAsync(cancellationToken))
        .Sum(reward.CountIn);

    /// <summary>Rewards by id that this customer can't have again.</summary>
    public async Task<HashSet<int>> UsedUpAsync(string userId, IEnumerable<LoyaltyReward> rewards, CancellationToken cancellationToken = default)
    {
        var used = new HashSet<int>();
        foreach (LoyaltyReward reward in rewards.Where(r => r.MaxPerCustomer is not null))
        {
            if (await TimesTakenAsync(userId, reward, cancellationToken) >= reward.MaxPerCustomer)
            {
                used.Add(reward.Id);
            }
        }

        return used;
    }

    /// <summary>Points the owner gives or takes by hand, such as for a cash sale.</summary>
    public async Task GiveAsync(string userId, int points, string note, CancellationToken cancellationToken = default)
    {
        db.LoyaltyEntries.Add(Entry(userId, points, null, note));
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>How many paid orders from before the program started could still give points.</summary>
    public async Task<int> UncountedOrdersAsync(CancellationToken cancellationToken = default) =>
        await db.Orders.CountAsync(IsUncounted(await ProgramAsync(cancellationToken)), cancellationToken);

    private Expression<Func<Order, bool>> IsUncounted(LoyaltyProgram rules)
    {
        bool customToo = rules.CountCustomOrders;
        return o => o.PaymentStatus == PaymentStatuses.Paid && (customToo || o.CustomRequestId == null) &&
                    db.Users.Any(u => u.Id == o.CustomerId) && !db.LoyaltyEntries.Any(e => e.OrderId == o.Id);
    }

    /// <summary>Gives points for paid orders from before the program started.</summary>
    /// <returns>How many orders got points.</returns>
    public async Task<int> CountPastOrdersAsync(CancellationToken cancellationToken = default)
    {
        List<int> orders = await db.Orders.AsNoTracking()
            .Where(IsUncounted(await ProgramAsync(cancellationToken)))
            .OrderBy(o => o.Id).Select(o => o.Id).ToListAsync(cancellationToken);
        int counted = 0;
        foreach (int id in orders)
        {
            counted += await SyncOrderAsync(db, id, clock.GetUtcNow(), cancellationToken, isPast: true) ? 1 : 0;
        }

        return counted;
    }

    /// <summary>What an order earned, such as "120 crumbs", or null for nothing.</summary>
    public static async Task<string?> EarnedAsync(StoreDbContext db, int orderId, CancellationToken cancellationToken = default)
    {
        int points = await db.LoyaltyEntries.Where(e => e.OrderId == orderId).SumAsync(e => e.Points, cancellationToken);
        return points > 0 ? (await ProgramAsync(db, cancellationToken)).Points(points) : null;
    }

    private LoyaltyEntry Entry(string userId, int points, string? key, string note) =>
        new() { UserId = userId, Points = points, Key = key, Note = note, At = clock.GetUtcNow(), SpendableOn = calendar.Today };

    private static string OrderKey(int orderId) => $"order:{orderId}";

    /// <summary>
    /// Makes someone's points match an order after it is paid, refunded or moved to their account. It is safe to do
    /// again. A reward used on an order that was refunded can be used again.
    /// </summary>
    /// <param name="isPast">Also count an order from before the program started.</param>
    /// <returns>Whether the order gives points.</returns>
    public static async Task<bool> SyncOrderAsync(
        StoreDbContext db, int orderId, DateTimeOffset now, CancellationToken cancellationToken = default, bool isPast = false)
    {
        Order? order = await db.Orders.AsNoTracking().Include(o => o.Items).FirstOrDefaultAsync(o => o.Id == orderId, cancellationToken);
        if (order is null || order.PaymentStatus is PaymentStatuses.Refunding or PaymentStatuses.Pending)
        {
            return false; // Not settled yet. Whoever settles it asks again.
        }

        if (order is { PaymentStatus: PaymentStatuses.Refunded, IsReward: false, PromoCode: { } typed })
        {
            // A code for the first so many orders has room again. Counted from the orders, so doing this twice is fine.
            int still = await db.Orders.CountAsync(
                o => o.PromoCode == typed && (o.PaymentStatus == PaymentStatuses.Paid || o.PaymentStatus == PaymentStatuses.Refunding), cancellationToken);
            await db.PromoCodes.Where(p => p.Code == typed && p.RewardId == null && p.TimesUsed > still)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.TimesUsed, still), cancellationToken);
        }

        await SyncSwitchAsync(db, order, now, cancellationToken);
        if (order is { IsReward: true, PaymentStatus: PaymentStatuses.Refunded } && !await WasSwitchedAsync(db, order, cancellationToken))
        {
            await GiveRewardBackAsync(db, order, now, cancellationToken);
        }

        if (order.PaymentStatus == PaymentStatuses.Refunded && order.Items.Any(i => i.IsRewardBack))
        {
            // The points for the old reward just went away. If its order was refunded first, the reward itself comes back now.
            Order? old = await db.Orders.AsNoTracking()
                .Where(o => o.Id < order.Id && o.CustomerId == order.CustomerId && o.PickupDate == order.PickupDate && !o.IsCustomOrder && o.IsReward)
                .OrderByDescending(o => o.Id).FirstOrDefaultAsync(cancellationToken);
            if (old?.PaymentStatus == PaymentStatuses.Refunded && !await WasSwitchedAsync(db, old, cancellationToken))
            {
                await GiveRewardBackAsync(db, old, now, cancellationToken);
                await db.SaveChangesAsync(cancellationToken);
            }
        }

        string key = OrderKey(orderId);
        LoyaltyEntry? earned = await db.LoyaltyEntries.SingleOrDefaultAsync(e => e.Key == key, cancellationToken);
        LoyaltyProgram rules = await ProgramAsync(db, cancellationToken);
        bool isPaid = order.PaymentStatus == PaymentStatuses.Paid;
        if (earned is null)
        {
            if (!isPaid || !rules.IsOn || order.CustomRequestId is not null && !rules.CountCustomOrders ||
                !isPast && (order.PaidAt is null || order.PaidAt < rules.StartedAt) ||
                !await db.Users.AnyAsync(u => u.Id == order.CustomerId, cancellationToken))
            {
                return false;
            }

            earned = new LoyaltyEntry
            {
                UserId = order.CustomerId, Key = key, OrderId = orderId, Rate = rules.PointsPerDollar, Note = $"Order #{orderId}",
                At = order.PaidAt ?? now, SpendableOn = await ReadyOnAsync(db, order, cancellationToken)
            };
            db.LoyaltyEntries.Add(earned);
        }

        earned.Points = isPaid ? (int)(order.KeptCents * earned.Rate!.Value / 100) : 0;
        await SyncFirstOrderAsync(db, order, rules, isPaid && order.KeptCents > 0, cancellationToken); // a free order isn't one they paid for
        await db.SaveChangesAsync(cancellationToken);
        return earned.Points > 0;
    }

    /// <summary>
    /// Gives back the points for a reward this order switched away from. Like earned points, they're ready after the pickup, so
    /// nobody spends them and then cancels the switch, which takes them away again.
    /// </summary>
    private static async Task SyncSwitchAsync(StoreDbContext db, Order order, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (!order.Items.Any(i => i.IsRewardBack))
        {
            return;
        }

        string key = $"switch:{order.Id}";
        LoyaltyEntry? back = await db.LoyaltyEntries.SingleOrDefaultAsync(e => e.Key == key, cancellationToken);
        if (back is null)
        {
            Order? old = await db.Orders.AsNoTracking()
                .Where(o => o.Id < order.Id && o.CustomerId == order.CustomerId && o.PickupDate == order.PickupDate && !o.IsCustomOrder && o.IsReward &&
                            (o.PaymentStatus == PaymentStatuses.Paid || o.PaymentStatus == PaymentStatuses.Refunding))
                .OrderByDescending(o => o.Id).FirstOrDefaultAsync(cancellationToken);
            int? points = old is null ? null
                : await db.PromoCodes.Where(p => p.Code == old.PromoCode).Select(p => p.RewardPoints).FirstOrDefaultAsync(cancellationToken);
            if (points is null or <= 0 || order.PaymentStatus != PaymentStatuses.Paid)
            {
                return;
            }

            back = new LoyaltyEntry
            {
                UserId = order.CustomerId, Key = key, Rate = points, Note = $"{old!.PromoName ?? "Reward"}, switched for another offer",
                At = order.PaidAt ?? now, SpendableOn = await ReadyOnAsync(db, order, cancellationToken)
            };
            db.LoyaltyEntries.Add(back);
        }

        back.Points = order.PaymentStatus == PaymentStatuses.Paid ? back.Rate ?? 0 : 0;
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Whether a later order already gives the points for this order's reward back.</summary>
    private static async Task<bool> WasSwitchedAsync(StoreDbContext db, Order order, CancellationToken cancellationToken)
    {
        Order? next = await db.Orders.AsNoTracking().Include(o => o.Items)
            .Where(o => o.Id > order.Id && o.CustomerId == order.CustomerId && o.PickupDate == order.PickupDate && !o.IsCustomOrder &&
                        o.PromoCode != null && o.PaymentStatus == PaymentStatuses.Paid)
            .OrderBy(o => o.Id).FirstOrDefaultAsync(cancellationToken);
        return next?.Items.Any(i => i.IsRewardBack) == true;
    }

    /// <summary>The pickup day, or the day after when the order can still be cancelled then, so nobody spends points and then cancels.</summary>
    private static async Task<DateOnly> ReadyOnAsync(StoreDbContext db, Order order, CancellationToken cancellationToken)
    {
        DateOnly? deadline = await db.PickupDays.Where(d => d.Date == order.PickupDate).Select(d => d.FreeRefundDeadlineDate).FirstOrDefaultAsync(cancellationToken);
        return deadline >= order.PickupDate ? order.PickupDate.AddDays(1) : order.PickupDate;
    }

    /// <summary>The extra for a first order goes with that order, so cancelling it doesn't leave free points behind.</summary>
    private static async Task SyncFirstOrderAsync(StoreDbContext db, Order order, LoyaltyProgram rules, bool isPaid, CancellationToken cancellationToken)
    {
        string key = $"first:{order.CustomerId}";
        LoyaltyEntry? extra = await db.LoyaltyEntries.SingleOrDefaultAsync(e => e.Key == key, cancellationToken);
        if (extra?.OrderId == order.Id)
        {
            extra.Points = isPaid ? extra.Rate ?? 0 : 0;
        }
        else if (isPaid && rules is { IsOn: true, FirstOrderPoints: > 0 } && extra is null or { Points: 0 } &&
                 !await db.LoyaltyEntries.AnyAsync(e => e.UserId == order.CustomerId && e.OrderId != null && e.OrderId != order.Id && e.Points > 0, cancellationToken))
        {
            if (extra is null)
            {
                db.LoyaltyEntries.Add(extra = new LoyaltyEntry { UserId = order.CustomerId, Key = key, Note = "First order" });
            }

            extra.OrderId = order.Id;
            extra.Points = rules.FirstOrderPoints;
            extra.Rate = rules.FirstOrderPoints;
            extra.At = order.PaidAt ?? order.CreatedAt;
            extra.SpendableOn = await ReadyOnAsync(db, order, cancellationToken);
        }
    }

    private static async Task GiveRewardBackAsync(StoreDbContext db, Order order, DateTimeOffset now, CancellationToken cancellationToken)
    {
        PromoCode? promo = await db.PromoCodes.FirstOrDefaultAsync(p => p.Code == order.PromoCode && p.RewardId != null, cancellationToken);
        if (promo is null)
        {
            return;
        }

        // Counted from the orders, so doing this twice can't give it back twice.
        int used = await db.Orders.CountAsync(
            o => o.PromoCode == promo.Code && (o.PaymentStatus == PaymentStatuses.Paid || o.PaymentStatus == PaymentStatuses.Refunding), cancellationToken);
        if (used < promo.TimesUsed && promo.ExpiresOn is { } last)
        {
            // It may have run out while the order was waiting. Two weeks is time for another order. Someone who cancels
            // while it is still good gets no more time, or cancelling over and over would keep it good forever.
            DateOnly today = DateOnly.FromDateTime(now.UtcDateTime);
            bool hasTime = last >= (order.RefundedBy == StripeRefunds.ByCustomer ? today : today.AddDays(14));
            promo.ExpiresOn = hasTime ? last : today.AddDays(14);
        }

        promo.TimesUsed = used;
    }

    private async Task<T> OneAtATimeAsync<T>(Func<Task<T>> action, CancellationToken cancellationToken)
    {
        // One at a time, so two quick clicks can't spend the same points twice.
        await PickupOrders.StockGate.WaitAsync(cancellationToken);
        try
        {
            return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                db.ChangeTracker.Clear(); // a second try must not save what the first one had lined up
                await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
                T result = await action();
                await transaction.CommitAsync(cancellationToken);
                return result;
            });
        }
        finally
        {
            PickupOrders.StockGate.Release();
        }
    }
}
