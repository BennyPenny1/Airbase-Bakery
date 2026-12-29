using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Options;
using AirbaseBakery.Core.Security;
using Lib.Net.Http.WebPush;
using Lib.Net.Http.WebPush.Authentication;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Services;

/// <summary>What pops up on a phone.</summary>
/// <param name="Path">The page it opens, on this site.</param>
/// <param name="Tag">A newer notification with the same tag takes the place of the older one.</param>
public sealed record PhoneNotice(string Title, string Body, string Path, string? Tag = null);

/// <summary>
/// Notifications on phones and computers that turned them on, and the owner's choice of what to hear about. A
/// notification always comes on top of an email or a page, so one that can't be delivered never stops anything.
/// </summary>
public sealed class PhoneNotices(
    StoreDbContext db,
    IHttpClientFactory http,
    IOptions<PushOptions> options,
    IOptions<StripeOptions> site,
    TimeProvider clock,
    ILogger<PhoneNotices> logger)
{
    public const string HttpClientName = "push";
    private const int MostDevices = 10;

    /// <summary>The services browsers use. The address comes from the browser, so anything else could point the site at a server of someone's choosing.</summary>
    private static readonly string[] PushServices =
        ["fcm.googleapis.com", ".push.apple.com", ".push.services.mozilla.com", ".notify.windows.com"];

    public bool IsConfigured => !string.IsNullOrWhiteSpace(options.Value.PublicKey) && !string.IsNullOrWhiteSpace(options.Value.PrivateKey);

    public string? PublicKey => IsConfigured ? options.Value.PublicKey!.Trim() : null;

    public static string HashOf(string endpoint) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(endpoint)));

    public async Task<List<PushDevice>> DevicesAsync(string userId, CancellationToken cancellationToken = default)
    {
        List<PushDevice> devices = await db.PushDevices.AsNoTracking().Where(d => d.UserId == userId).OrderByDescending(d => d.Id).ToListAsync(cancellationToken);
        string? stamp = await db.Users.Where(u => u.Id == userId).Select(u => u.SecurityStamp).FirstOrDefaultAsync(cancellationToken);
        devices.ForEach(d => d.IsSignedOut = d.SecurityStamp != stamp);
        return devices;
    }

    /// <summary>
    /// Signs a phone up, or refreshes one that already is. It belongs to whoever is signed in on it now.
    /// </summary>
    /// <param name="securityStamp">Changes with the password. A phone still holding an old one hears nothing more until its owner signs in again.</param>
    public async Task<bool> AddAsync(
        string userId, string securityStamp, string? endpoint, string? publicKey, string? secret, string name, CancellationToken cancellationToken = default)
    {
        if (!IsConfigured || !IsPushService(endpoint) || !IsKey(publicKey, 65) || !IsKey(secret, 16))
        {
            return false;
        }

        string hash = HashOf(endpoint!);
        PushDevice? device = await db.PushDevices.FirstOrDefaultAsync(d => d.EndpointHash == hash, cancellationToken);
        if (device is null)
        {
            db.PushDevices.Add(device = new PushDevice { EndpointHash = hash, CreatedAt = clock.GetUtcNow(), WantsNews = await StartsWithNewsAsync() });
        }
        else if (device.UserId != userId)
        {
            (device.CreatedAt, device.WantsNews) = (clock.GetUtcNow(), await StartsWithNewsAsync());
        }

        (device.UserId, device.SecurityStamp, device.Endpoint) = (userId, securityStamp, endpoint!);
        (device.PublicKey, device.Secret, device.Name) = (publicKey!, secret!, name);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Two tabs at once: the other one already added it.
            db.Entry(device).State = EntityState.Detached;
            return await db.PushDevices.AnyAsync(d => d.EndpointHash == hash && d.UserId == userId, cancellationToken);
        }

        List<int> extra = await db.PushDevices.Where(d => d.UserId == userId).OrderByDescending(d => d.Id).Skip(MostDevices).Select(d => d.Id).ToListAsync(cancellationToken);
        if (extra.Count > 0)
        {
            await db.PushDevices.Where(d => extra.Contains(d.Id)).ExecuteDeleteAsync(cancellationToken);
        }

        return true;

        async Task<bool> StartsWithNewsAsync() => !await db.PickupReminderChoices.AnyAsync(c => c.UserId == userId && !c.NewsByPhone, cancellationToken);
    }

    public Task RemoveAsync(string userId, string endpointHash, CancellationToken cancellationToken = default) =>
        db.PushDevices.Where(d => d.UserId == userId && d.EndpointHash == endpointHash).ExecuteDeleteAsync(cancellationToken);

    public Task RemoveAsync(string userId, int id, CancellationToken cancellationToken = default) =>
        db.PushDevices.Where(d => d.UserId == userId && d.Id == id).ExecuteDeleteAsync(cancellationToken);

    /// <summary>Whether this customer's phones also hear about new pickup dates and offers.</summary>
    public Task SetNewsAsync(string userId, bool wanted, CancellationToken cancellationToken = default) =>
        db.PushDevices.Where(d => d.UserId == userId).ExecuteUpdateAsync(s => s.SetProperty(d => d.WantsNews, wanted), cancellationToken);

    /// <summary>How the owner hears about something, as last chosen on the Notifications page.</summary>
    public async Task<(bool Email, bool Phone)> ChoiceAsync(OwnerNotice notice, CancellationToken cancellationToken = default)
    {
        var chosen = await db.StoreSettings.AsNoTracking().OrderBy(s => s.Id)
            .Select(s => new { s.OwnerEmailNotices, s.OwnerPhoneNotices }).FirstOrDefaultAsync(cancellationToken);
        return (notice.AlwaysEmailed || (chosen?.OwnerEmailNotices?.Contains(notice.Key) ?? notice.StartsOn),
            chosen?.OwnerPhoneNotices?.Contains(notice.Key) ?? notice.StartsOn);
    }

    /// <summary>To every phone the owner added, unless they turned this kind off.</summary>
    public async Task ToOwnerAsync(OwnerNotice kind, PhoneNotice notice)
    {
        await SafelyAsync(async () => (await ChoiceAsync(kind)).Phone ? await SendAsync(Devices().Where(d => Owners().Contains(d.UserId)), notice) : 0);
    }

    /// <summary>To one customer, about something of theirs. Guests have no account, so they only get the email.</summary>
    public Task<int> ToCustomerAsync(string? userId, PhoneNotice notice) =>
        string.IsNullOrEmpty(userId) ? Task.FromResult(0) : SafelyAsync(() => SendAsync(Devices().Where(d => d.UserId == userId), notice));

    /// <summary>News for customers who want it on their phone. <paramref name="emails"/> narrows it to some of them.</summary>
    /// <param name="evenWithoutNews">The owner picked these customers herself, so it isn't news.</param>
    /// <returns>How many people it reached.</returns>
    public Task<int> ToCustomersAsync(PhoneNotice notice, IReadOnlyCollection<string>? emails = null, bool evenWithoutNews = false) =>
        SafelyAsync(() => SendAsync(News(emails, evenWithoutNews), notice));

    /// <summary>To customers with a paid order for one date, whether or not they want news.</summary>
    public Task<int> ToPaidCustomersAsync(DateOnly pickupDate, PhoneNotice notice) =>
        SafelyAsync(() => SendAsync(ForDate(pickupDate), notice));

    /// <summary>To the customers behind some orders.</summary>
    public Task<int> ToOrdersAsync(IReadOnlyCollection<int> orderIds, PhoneNotice notice) =>
        SafelyAsync(() => SendAsync(Devices().Where(d => db.Orders.Any(o => o.CustomerId == d.UserId && orderIds.Contains(o.Id))), notice));

    /// <summary>How many people would get a customer notification on their phone.</summary>
    public Task<int> CountNewsAsync(CancellationToken cancellationToken = default) =>
        !IsConfigured ? Task.FromResult(0) : News(null).Select(d => d.UserId).Distinct().CountAsync(cancellationToken);

    /// <summary>How many people signed up for news and offers, by email, on their phone, or both.</summary>
    /// <param name="alsoPhones">Whether to count those who only get it on their phone.</param>
    public async Task<int> CountSignedUpAsync(bool alsoPhones = true, CancellationToken cancellationToken = default)
    {
        IQueryable<PickupSubscriber> byEmail = db.PickupSubscribers.Where(s => s.IsSubscribed);
        int onlyByPhone = !IsConfigured || !alsoPhones ? 0 : await News(null)
            .Where(d => !db.Users.Any(u => u.Id == d.UserId && byEmail.Any(s => s.Email == u.Email!.ToLower())))
            .Select(d => d.UserId).Distinct().CountAsync(cancellationToken);
        return await byEmail.CountAsync(cancellationToken) + onlyByPhone;
    }

    public Task<int> CountPaidCustomersAsync(DateOnly pickupDate, CancellationToken cancellationToken = default) =>
        !IsConfigured ? Task.FromResult(0) : ForDate(pickupDate).Select(d => d.UserId).Distinct().CountAsync(cancellationToken);

    /// <summary>Leaves out phones signed in with a password that has since changed.</summary>
    private IQueryable<PushDevice> Devices() =>
        db.PushDevices.AsNoTracking().Where(d => db.Users.Any(u => u.Id == d.UserId && u.SecurityStamp == d.SecurityStamp));

    private IQueryable<string> Owners() =>
        from member in db.UserRoles join role in db.Roles on member.RoleId equals role.Id where role.Name == Roles.Owner select member.UserId;

    private IQueryable<PushDevice> News(IReadOnlyCollection<string>? emails, bool evenWithoutNews = false)
    {
        IQueryable<PushDevice> devices = Devices().Where(d => (d.WantsNews || evenWithoutNews) && !Owners().Contains(d.UserId));
        if (emails is null)
        {
            return devices;
        }

        List<string> addresses = emails.Select(e => e.Trim().ToUpperInvariant()).ToList();
        return devices.Where(d => db.Users.Any(u => u.Id == d.UserId && addresses.Contains(u.NormalizedEmail!)));
    }

    private IQueryable<PushDevice> ForDate(DateOnly date) =>
        Devices().Where(d => db.Orders.Any(o => o.CustomerId == d.UserId && o.PickupDate == date && o.PaymentStatus == PaymentStatuses.Paid));

    private async Task<int> SafelyAsync(Func<Task<int>> send)
    {
        if (!IsConfigured)
        {
            return 0;
        }

        try
        {
            return await send();
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Phone notifications could not be sent");
            return 0;
        }
    }

    /// <returns>How many people it reached.</returns>
    private async Task<int> SendAsync(IQueryable<PushDevice> to, PhoneNotice notice)
    {
        List<PushDevice> devices = await to.ToListAsync();
        if (devices.Count == 0)
        {
            return 0;
        }

        string content = JsonSerializer.Serialize(
            new { title = AsShown(notice).Title, body = AsShown(notice).Body, url = notice.Path, tag = notice.Tag }, JsonSerializerOptions.Web);
        var reached = new System.Collections.Concurrent.ConcurrentBag<string>();
        var gone = new System.Collections.Concurrent.ConcurrentBag<int>();
        await Parallel.ForEachAsync(devices, new ParallelOptions { MaxDegreeOfParallelism = 10 }, async (device, _) =>
        {
            try
            {
                await DeliverAsync(device, content);
                reached.Add(device.UserId);
            }
            catch (PushServiceClientException ex) when (ex.StatusCode is HttpStatusCode.Gone or HttpStatusCode.NotFound)
            {
                gone.Add(device.Id); // The app was removed, or notifications were turned off in the phone's settings.
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Notification for device {DeviceId} was not delivered", device.Id);
            }
        });

        if (!gone.IsEmpty)
        {
            List<int> ids = [.. gone];
            await db.PushDevices.Where(d => ids.Contains(d.Id)).ExecuteDeleteAsync();
        }

        return reached.Distinct().Count();
    }

    private async Task DeliverAsync(PushDevice device, string content)
    {
        // Apple refuses senders that don't say who they are.
        string origin = site.Value.PublicOrigin is { Length: > 0 } address && address.StartsWith("https://", StringComparison.Ordinal) ? address.TrimEnd('/') : "https://localhost";
        using var sender = new VapidAuthentication(PublicKey!, options.Value.PrivateKey!.Trim()) { Subject = origin };
        var client = new PushServiceClient(http.CreateClient(HttpClientName)) { AutoRetryAfter = false };
        var phone = new PushSubscription { Endpoint = device.Endpoint };
        phone.SetKey(PushEncryptionKeyName.P256DH, device.PublicKey);
        phone.SetKey(PushEncryptionKeyName.Auth, device.Secret);
        await client.RequestPushMessageDeliveryAsync(
            phone,
            new PushMessage(content) { TimeToLive = (int)TimeSpan.FromDays(1).TotalSeconds, Urgency = PushMessageUrgency.High },
            sender);
    }

    /// <summary>The words that fit.</summary>
    public static (string Title, string Body) AsShown(PhoneNotice notice) =>
        (Shorten(notice.Title, PhoneNoticeLimits.Title), Shorten(notice.Body, PhoneNoticeLimits.Text));

    private static string Shorten(string text, int most)
    {
        text = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (text.Length <= most)
        {
            return text;
        }

        int cut = char.IsHighSurrogate(text[most - 2]) ? most - 2 : most - 1; // never half an emoji
        return text[..cut].TrimEnd() + "…";
    }

    private static bool IsPushService(string? endpoint) =>
        endpoint is { Length: <= 2000 } && Uri.TryCreate(endpoint, UriKind.Absolute, out Uri? uri) &&
        uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && uri.UserInfo.Length == 0 &&
        PushServices.Any(s => s[0] == '.' ? uri.Host.EndsWith(s, StringComparison.OrdinalIgnoreCase) : uri.Host.Equals(s, StringComparison.OrdinalIgnoreCase));

    private static bool IsKey(string? value, int length)
    {
        try
        {
            return value is { Length: <= 100 } && System.Buffers.Text.Base64Url.DecodeFromChars(value.TrimEnd('=')).Length == length;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
