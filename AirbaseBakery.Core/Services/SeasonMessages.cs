using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Services;

public enum SeasonMessageState
{
    Off,

    /// <summary>Its season hasn't started.</summary>
    Planned,

    /// <summary>It goes out this morning, or within minutes.</summary>
    Next,

    /// <summary>The season is on, but nothing can be ordered.</summary>
    WaitingForPickup,

    /// <summary>The season is on, but the shop is closed or paused.</summary>
    WaitingForShop,
    Sent
}

/// <summary>
/// The greeting customers get when a season starts, with the season's code when there is one. It goes out once a season:
/// by itself on the first morning customers can order, or when the owner turns it on while the season is running.
/// Changing its words never sends it.
/// </summary>
public sealed class SeasonMessages(
    StoreDbContext db,
    PickupBroadcastService broadcast,
    PickupScheduleService schedule,
    StoreCalendar calendar,
    ShopStatus shop,
    PhoneNotices phones,
    TimeProvider clock)
{
    /// <summary>As the owner set it up, or off with the built-in words.</summary>
    public async Task<SeasonMessage> GetAsync(string seasonKey, CancellationToken cancellationToken = default) =>
        await db.SeasonMessages.AsNoTracking().SingleOrDefaultAsync(m => m.SeasonKey == seasonKey, cancellationToken) ?? new SeasonMessage { SeasonKey = seasonKey };

    /// <summary>Saves the switch and the words. Built-in words stay built in, so they can still be improved.</summary>
    public async Task SaveAsync(Season season, bool isOn, SeasonMessage words, CancellationToken cancellationToken = default)
    {
        static string? Own(string? text, string builtIn) =>
            string.IsNullOrWhiteSpace(text) || text.ReplaceLineEndings("\n").Trim() == builtIn ? null : text.Trim();
        SeasonMessage? message = await db.SeasonMessages.SingleOrDefaultAsync(m => m.SeasonKey == season.Key, cancellationToken);
        if (message is null)
        {
            db.SeasonMessages.Add(message = new SeasonMessage { SeasonKey = season.Key });
        }

        message.IsOn = isOn;
        message.Subject = Own(words.Subject, season.Subject);
        message.Headline = Own(words.Headline, season.Greeting);
        message.Body = Own(words.Body, season.Message);
        message.Ending = words.Ending.TrimToNull();
        (message.PhoneTitle, message.PhoneText, message.AlsoPhones) = (words.PhoneTitle.TrimToNull(), words.PhoneText.TrimToNull(), words.AlsoPhones);
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>The message as it would go out.</summary>
    /// <param name="promo">The season's code, or null to leave it out.</param>
    /// <param name="canOrder">Whether the button can go to the shop. Otherwise it goes to custom orders.</param>
    public static EmailDraft Draft(Season season, SeasonMessage words, PromoCode? promo, IReadOnlyList<Product> bakes, bool canOrder = true) => new(
        words.Subject.TrimToNull() ?? season.Subject,
        words.Headline.TrimToNull() ?? season.Greeting,
        words.Body.TrimToNull() ?? season.Message,
        CtaLabel: canOrder ? null : EmailDraft.RequestLabel,
        IncludeMenu: false,
        IncludePickupInfo: false,
        AlsoPhones: words.AlsoPhones,
        SeasonKey: season.Key,
        Promo: promo,
        PromoBakes: bakes,
        PhoneTitle: words.PhoneTitle.TrimToNull(),
        PhoneText: words.PhoneText.TrimToNull(),
        Ending: words.Ending.TrimToNull());

    /// <summary>Where each season's message stands.</summary>
    public async Task<Dictionary<string, SeasonMessageState>> StatesAsync(CancellationToken cancellationToken = default)
    {
        Dictionary<string, SeasonMessage> saved = await db.SeasonMessages.AsNoTracking().ToDictionaryAsync(m => m.SeasonKey, cancellationToken);
        var states = new Dictionary<string, SeasonMessageState>();
        SeasonCalendar seasons = await calendar.GetSeasonsAsync(cancellationToken);
        foreach (Season season in Seasons.All)
        {
            SeasonDates run = seasons.CurrentOrNext(season, calendar.Today);
            SeasonMessage? message = saved.GetValueOrDefault(season.Key);
            states[season.Key] = message?.SentForRun == run.Start ? SeasonMessageState.Sent
                : message is not { IsOn: true } ? SeasonMessageState.Off
                : !run.Contains(calendar.Today) ? SeasonMessageState.Planned
                : await shop.WhyClosedAsync(cancellationToken) is not null ? SeasonMessageState.WaitingForShop
                : await schedule.IsTakingOrdersAsync(cancellationToken) ? SeasonMessageState.Next
                : SeasonMessageState.WaitingForPickup;
        }

        return states;
    }

    /// <summary>Whether its season is on and so is the message. From then on it goes out by itself, and saving doesn't send it.</summary>
    public async Task<bool> IsRunningAsync(Season season, CancellationToken cancellationToken = default) =>
        (await calendar.GetSeasonsAsync(cancellationToken)).On(calendar.Today) == season && (await GetAsync(season.Key, cancellationToken)).IsOn;

    /// <summary>Sends the message if saving is what started it: the owner turned it on, or moved the season to today.</summary>
    /// <param name="wasRunning"><see cref="IsRunningAsync"/> before the save.</param>
    public async Task<CampaignSendResult?> SendIfStartedAsync(Season season, bool wasRunning, string siteOrigin, CancellationToken cancellationToken = default) =>
        !wasRunning && await IsRunningAsync(season, cancellationToken) ? await SendDueAsync(siteOrigin, isMorning: true, cancellationToken) : null;

    /// <summary>Whether saving with the message on, in its season, would send it right away.</summary>
    public async Task<bool> WouldSendAsync(Season season, CancellationToken cancellationToken = default) =>
        !await IsRunningAsync(season, cancellationToken) &&
        (await GetAsync(season.Key, cancellationToken)).SentForRun != await StartAsync(season, cancellationToken) &&
        await shop.IsTakingOrdersAsync(cancellationToken);

    private async Task<DateOnly> StartAsync(Season season, CancellationToken cancellationToken) =>
        (await calendar.GetSeasonsAsync(cancellationToken)).CurrentOrNext(season, calendar.Today).Start;

    /// <summary>Sends today's season's message once in each run, from its first morning and as soon as something can be ordered.</summary>
    /// <param name="isMorning">Send it whatever the time is, because the owner is right there.</param>
    /// <returns>What was sent, or null when it wasn't its turn.</returns>
    public async Task<CampaignSendResult?> SendDueAsync(string? siteOrigin, bool isMorning = false, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(siteOrigin) || (await calendar.GetSeasonsAsync(cancellationToken)).On(calendar.Today) is not { } season ||
            !isMorning && calendar.Local(clock.GetUtcNow()).Hour < PromoMailing.Hour ||
            await GetAsync(season.Key, cancellationToken) is not { IsOn: true } message ||
            !await shop.IsTakingOrdersAsync(cancellationToken) ||
            !await HasReadersAsync(message, cancellationToken)) // it waits for the first person who signs up
        {
            return null;
        }

        return await SendAsync(season, siteOrigin, true, cancellationToken);
    }

    /// <summary>Whether anyone would get it, the way it goes out: by email, or on phones too.</summary>
    public async Task<bool> HasReadersAsync(SeasonMessage message, CancellationToken cancellationToken = default) =>
        await phones.CountSignedUpAsync(message.AlsoPhones, cancellationToken) > 0;

    /// <summary>Sends the greeting although nothing can be ordered: without the code, and with a button to custom orders.</summary>
    public async Task<CampaignSendResult?> SendAnywayAsync(Season season, string siteOrigin, CancellationToken cancellationToken = default) =>
        !await IsRunningAsync(season, cancellationToken) || await shop.WhyClosedAsync(cancellationToken) is not null ||
        !await HasReadersAsync(await GetAsync(season.Key, cancellationToken), cancellationToken)
            ? null
            : await SendAsync(season, siteOrigin, await schedule.IsTakingOrdersAsync(cancellationToken), cancellationToken);

    private async Task<CampaignSendResult?> SendAsync(Season season, string siteOrigin, bool canOrder, CancellationToken cancellationToken)
    {
        // Marked first, so nobody gets it twice. "Send to the rest" is there for whoever it doesn't reach.
        DateOnly run = await StartAsync(season, cancellationToken);
        if (await db.SeasonMessages.Where(m => m.SeasonKey == season.Key && m.IsOn && (m.SentForRun == null || m.SentForRun != run))
                .ExecuteUpdateAsync(s => s.SetProperty(m => m.SentForRun, run), cancellationToken) == 0)
        {
            return null;
        }

        SeasonMessage message = await GetAsync(season.Key, cancellationToken);
        string? code = canOrder
            ? await db.PromoCodes.Where(p => p.SeasonKey == season.Key && p.IsActive && p.StartsOn <= calendar.Today).OrderByDescending(p => p.Id).Select(p => p.Code).FirstOrDefaultAsync(cancellationToken)
            : null;
        (PromoCode? promo, List<Product> bakes) = await broadcast.SeasonPromoAsync(code, cancellationToken);
        // Everyone gets it even if the page that started it is closed.
        return await broadcast.SendCampaignAsync(Draft(season, message, promo, bakes, canOrder), siteOrigin, CancellationToken.None);
    }
}
