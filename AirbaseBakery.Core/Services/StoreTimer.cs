using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace AirbaseBakery.Core.Services;

/// <summary>
/// Runs everything that happens by itself, every 15 minutes: retries, promo and season emails. Pickup reminders go every 5,
/// so "30 minutes before" is close to that.
/// It also checks for published pickup dates whose ordering window has closed, and sends the owner
/// a single final baking-summary notification (idempotent via PickupDay.CutoffNotificationSentAt).
/// </summary>
public sealed class StoreTimer(
    IServiceScopeFactory scopeFactory,
    ILogger<StoreTimer> logger) : BackgroundService
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromMinutes(5);
    private const int RemindersOnly = 3; // everything else runs every third time

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Brief startup delay so migrations and seeding finish cleanly.
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        for (int round = 0; !stoppingToken.IsCancellationRequested; round = (round + 1) % RemindersOnly)
        {
            try
            {
                if (round == 0)
                {
                    await CheckClosedWindowsAsync(stoppingToken);
                }
                else
                {
                    await SendRemindersAsync(stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "The timer could not finish its round.");
            }

            try
            {
                await Task.Delay(CheckInterval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private async Task SendRemindersAsync(CancellationToken cancellationToken)
    {
        using IServiceScope scope = scopeFactory.CreateScope();
        await scope.ServiceProvider.GetRequiredService<PickupReminders>()
            .SendDueAsync(scope.ServiceProvider.GetRequiredService<IOptions<StripeOptions>>().Value.PublicOrigin, cancellationToken);
    }

    public async Task CheckClosedWindowsAsync(CancellationToken cancellationToken = default)
    {
        using IServiceScope scope = scopeFactory.CreateScope();
        StoreDbContext db = scope.ServiceProvider.GetRequiredService<StoreDbContext>();
        StoreCalendar calendar = scope.ServiceProvider.GetRequiredService<StoreCalendar>();
        OrderNotifications notifications = scope.ServiceProvider.GetRequiredService<OrderNotifications>();
        string? publicOrigin = scope.ServiceProvider.GetRequiredService<IOptions<StripeOptions>>().Value.PublicOrigin;

        DateOnly today = calendar.Today;
        await TryAsync("follow the seasons", () => scope.ServiceProvider.GetRequiredService<SeasonArchive>().FollowAsync(cancellationToken));
        await TryAsync("confirm missed payments", () => scope.ServiceProvider.GetRequiredService<StripeWebhook>().ConfirmMissedPaymentsAsync(cancellationToken));
        await TryAsync("finish refunds", () => scope.ServiceProvider.GetRequiredService<StripeRefunds>().FinishInterruptedAsync(cancellationToken));
        await TryAsync("expire prices", () => scope.ServiceProvider.GetRequiredService<CustomRequestExpiry>().ExpirePastDueQuotesAsync(cancellationToken));
        await TryAsync("remove old requests", () => scope.ServiceProvider.GetRequiredService<AccountData>().RemoveOldRequestsAsync(cancellationToken));
        await TryAsync("retry emails", () => notifications.RetryUnsentConfirmationsAsync(today, publicOrigin, cancellationToken));

        await TryAsync("send promo emails", () => scope.ServiceProvider.GetRequiredService<PromoMailing>().SendDueAsync(publicOrigin, cancellationToken));

        await TryAsync("send season message", () => scope.ServiceProvider.GetRequiredService<SeasonMessages>().SendDueAsync(publicOrigin, cancellationToken: cancellationToken));

        await TryAsync("send pickup reminders", () => scope.ServiceProvider.GetRequiredService<PickupReminders>().SendDueAsync(publicOrigin, cancellationToken));

        // A hidden day still has to be baked for if people paid.
        List<int> closedIds = await db.PickupDays.AsNoTracking()
            .Where(d => (d.IsPublished || db.Orders.Any(o => o.PickupDate == d.Date && o.PaymentStatus == PaymentStatuses.Paid)) &&
                        d.CutoffNotificationSentAt == null &&
                        d.Date >= today.AddDays(-1) &&
                        (d.OrdersClosedManually || (d.OrderCutoffDate != null && today > d.OrderCutoffDate)))
            .Select(d => d.Id)
            .ToListAsync(cancellationToken);

        foreach (int id in closedIds)
        {
            await notifications.SendPickupCutoffSummaryAsync(id, publicOrigin is null ? null : $"{publicOrigin.TrimEnd('/')}/Owner/Planner?pickupDayId={id}", cancellationToken);
        }

        // One job failing must not stop the others until the next round.
        async Task TryAsync(string job, Func<Task> run)
        {
            try
            {
                await run();
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "The timer could not {Job}", job);
            }
        }
    }
}
