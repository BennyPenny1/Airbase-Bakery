using System.Text.Json;
using AirbaseBakery.Core.Cart;
using Microsoft.AspNetCore.DataProtection;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>
/// Keeps the shopping cart (product id → quantity) in an encrypted, HttpOnly cookie, so carts work for guests,
/// survive sign-in, and need no server session state (safe across multiple App Service instances once
/// Data Protection keys are shared). Prices are never stored here; they are always re-read from the database.
/// </summary>
public sealed class CartCookie(IHttpContextAccessor accessor, IDataProtectionProvider protection)
{
    public const string CookieName = "abk_cart";
    private readonly IDataProtector protector = protection.CreateProtector("AirbaseBakery.Cart.v1");
    private CartState? cached;

    private sealed record CartState(DateOnly? PickupDate, Dictionary<int, int> Items);

    private HttpContext Http => accessor.HttpContext ?? throw new InvalidOperationException("No active HTTP request.");

    private CartState ReadState()
    {
        if (cached is not null)
        {
            return cached;
        }

        cached = new CartState(null, []);
        if (Http.Request.Cookies.TryGetValue(CookieName, out string? value) && !string.IsNullOrEmpty(value))
        {
            try
            {
                string json = protector.Unprotect(value);
                using JsonDocument doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                    doc.RootElement.TryGetProperty("Items", out JsonElement itemsEl))
                {
                    DateOnly? date = null;
                    if (doc.RootElement.TryGetProperty("PickupDate", out JsonElement dateEl) &&
                        dateEl.ValueKind == JsonValueKind.String &&
                        DateOnly.TryParse(dateEl.GetString(), out DateOnly parsed))
                    {
                        date = parsed;
                    }

                    var rawItems = JsonSerializer.Deserialize<Dictionary<int, int>>(itemsEl.GetRawText()) ?? [];
                    cached = new CartState(date, CartLimits.Normalize(rawItems));
                }
                else
                {
                    var legacy = JsonSerializer.Deserialize<Dictionary<int, int>>(json) ?? [];
                    cached = new CartState(null, CartLimits.Normalize(legacy));
                }
            }
            catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or JsonException)
            {
                /* tampered or old key: start empty */
            }
        }

        return cached;
    }

    public IReadOnlyDictionary<int, int> Read() => ReadState().Items;

    public DateOnly? PickupDate => ReadState().PickupDate;

    public int ItemCount => ReadState().Items.Values.Sum();

    public void SetPickupDate(DateOnly? pickupDate)
    {
        CartState state = ReadState();
        Write(new CartState(pickupDate, new Dictionary<int, int>(state.Items)));
    }

    public void Add(int productId, int quantity, DateOnly? pickupDate = null)
    {
        CartState state = ReadState();
        bool switchingDate = pickupDate.HasValue && state.PickupDate.HasValue && state.PickupDate != pickupDate;
        var cart = switchingDate ? new Dictionary<int, int>() : new Dictionary<int, int>(state.Items);
        cart[productId] = cart.GetValueOrDefault(productId) + Math.Max(quantity, 1);
        Write(new CartState(pickupDate ?? state.PickupDate, cart));
    }

    public void Set(int productId, int quantity)
    {
        CartState state = ReadState();
        var cart = new Dictionary<int, int>(state.Items);
        if (quantity <= 0)
        {
            cart.Remove(productId);
        }
        else
        {
            cart[productId] = quantity;
        }

        Write(new CartState(cart.Count == 0 ? null : state.PickupDate, cart));
    }

    public void Remove(int productId) => Set(productId, 0);

    /// <summary>Reconciles the encrypted cookie with validated live items (no-op if response already started).</summary>
    public void Sync(DateOnly? pickupDate, IReadOnlyDictionary<int, int> validItems)
    {
        Dictionary<int, int> normalized = CartLimits.Normalize(validItems);
        DateOnly? effectiveDate = normalized.Count == 0 ? null : pickupDate;
        cached = new CartState(effectiveDate, normalized);
        if (Http.Response.HasStarted)
        {
            return;
        }

        if (cached.Items.Count == 0)
        {
            Http.Response.Cookies.Delete(CookieName);
            return;
        }

        Write(cached);
    }

    public void Clear()
    {
        cached = new CartState(null, []);
        if (!Http.Response.HasStarted)
        {
            Http.Response.Cookies.Delete(CookieName);
        }
    }

    private void Write(CartState state)
    {
        Dictionary<int, int> normalized = CartLimits.Normalize(state.Items);
        cached = new CartState(normalized.Count == 0 ? null : state.PickupDate, normalized);
        if (Http.Response.HasStarted)
        {
            return;
        }

        if (cached.Items.Count == 0)
        {
            Http.Response.Cookies.Delete(CookieName);
            return;
        }

        Http.Response.Cookies.Append(
            CookieName,
            protector.Protect(JsonSerializer.Serialize(cached)),
            new CookieOptions
            {
                HttpOnly = true,
                Secure = Http.Request.IsHttps,
                SameSite = SameSiteMode.Lax,
                IsEssential = true,
                MaxAge = TimeSpan.FromDays(14)
            });
    }
}