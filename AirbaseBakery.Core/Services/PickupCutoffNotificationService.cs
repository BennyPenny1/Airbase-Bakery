using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace AirbaseBakery.Core.Services;

/// <summary>
/// Periodically checks for published pickup dates whose ordering window has closed and sends the owner
/// a single final baking-summary notification (idempotent via PickupDay.CutoffNotificationSentAt).
/// </summary>
public sealed class PickupCutoffNotificationService(
    IServiceScopeFactory scopeFactory,
    ILogger<PickupCutoffNotificationService> logger) : BackgroundService
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromMinutes(15);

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

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await CheckClosedWindowsAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Error checking closed pickup windows for owner summary notifications.");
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

    public async Task CheckClosedWindowsAsync(CancellationToken cancellationToken = default)
    {
        using IServiceScope scope = scopeFactory.CreateScope();
        StoreDbContext db = scope.ServiceProvider.GetRequiredService<StoreDbContext>();
        StoreCalendar calendar = scope.ServiceProvider.GetRequiredService<StoreCalendar>();
        OrderNotifications notifications = scope.ServiceProvider.GetRequiredService<OrderNotifications>();
        StripePaymentIntents stripe = scope.ServiceProvider.GetRequiredService<StripePaymentIntents>();
        string? publicOrigin = scope.ServiceProvider.GetRequiredService<IOptions<StripeOptions>>().Value.PublicOrigin;
        TimeProvider clock = scope.ServiceProvider.GetRequiredService<TimeProvider>();

        await scope.ServiceProvider.GetRequiredService<CheckoutHolds>().ReleaseAbandonedAsync(cancellationToken);
        await CustomRequestExpiry.ExpirePastDueQuotesAsync(db, calendar, stripe, notifications, clock, cancellationToken);

        await scope.ServiceProvider.GetRequiredService<AccountData>().RemoveOldRequestsAsync(cancellationToken);

        DateOnly today = calendar.Today;
        await notifications.RetryUnsentConfirmationsAsync(today, publicOrigin, cancellationToken);

        List<int> closedIds = await db.PickupDays.AsNoTracking()
            .Where(d => d.IsPublished &&
                        d.CutoffNotificationSentAt == null &&
                        d.Date >= today.AddDays(-1) &&
                        (d.OrdersClosedManually || (d.OrderCutoffDate != null && today > d.OrderCutoffDate)))
            .Select(d => d.Id)
            .ToListAsync(cancellationToken);

        foreach (int id in closedIds)
        {
            await notifications.SendPickupCutoffSummaryAsync(id, cancellationToken: cancellationToken);
        }
    }
}
