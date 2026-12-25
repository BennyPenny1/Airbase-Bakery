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

    /// <param name="Notice">What changed by itself since the customer last looked at the cart.</param>
    /// <param name="OrderId">The order this exact cart went to checkout as. Forgotten as soon as the customer changes the cart.</param>
    private sealed record CartState(DateOnly? PickupDate, Dictionary<int, int> Items, string? Notice = null, int? OrderId = null);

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
                    string? notice = doc.RootElement.TryGetProperty("Notice", out JsonElement noticeEl) ? noticeEl.GetString() : null;
                    int? orderId = doc.RootElement.TryGetProperty("OrderId", out JsonElement orderEl) &&
                                   orderEl.ValueKind == JsonValueKind.Number
                        ? orderEl.GetInt32()
                        : null;
                    cached = new CartState(date, CartLimits.Normalize(rawItems), notice, orderId);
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

    public int? OrderId => ReadState().OrderId;

    public void CheckedOutAs(int orderId) => Write(ReadState() with { OrderId = orderId });

    /// <summary>Empties the cart once its order is paid. A cart filled since then is left alone.</summary>
    public void ClearIfCheckedOutAs(int orderId)
    {
        if (OrderId == orderId)
        {
            Clear();
        }
    }

    public void SetPickupDate(DateOnly? pickupDate)
    {
        CartState state = ReadState();
        Write(new CartState(pickupDate, new Dictionary<int, int>(state.Items), state.Notice));
    }

    public void Add(int productId, int quantity, DateOnly? pickupDate = null)
    {
        CartState state = ReadState();
        bool switchingDate = pickupDate.HasValue && state.PickupDate.HasValue && state.PickupDate != pickupDate;
        var cart = switchingDate ? new Dictionary<int, int>() : new Dictionary<int, int>(state.Items);
        cart[productId] = cart.GetValueOrDefault(productId) + Math.Max(quantity, 1);
        Write(new CartState(pickupDate ?? state.PickupDate, cart, state.Notice));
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

        Write(new CartState(cart.Count == 0 ? null : state.PickupDate, cart, state.Notice));
    }

    public void Remove(int productId) => Set(productId, 0);

    /// <summary>Matches the cart to what can still be ordered, keeping a note to show the customer when that changed something.</summary>
    public void Sync(DateOnly? pickupDate, IReadOnlyDictionary<int, int> validItems, string? notice = null) =>
        Write(new CartState(pickupDate, CartLimits.Normalize(validItems), notice ?? ReadState().Notice, OrderId));

    /// <summary>The note about what changed, once.</summary>
    public string? TakeNotice()
    {
        CartState state = ReadState();
        if (state.Notice is not null)
        {
            Write(state with { Notice = null });
        }

        return state.Notice;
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
        cached = state with { PickupDate = normalized.Count == 0 ? null : state.PickupDate, Items = normalized };
        if (Http.Response.HasStarted)
        {
            return;
        }

        if (cached.Items.Count == 0 && cached.Notice is null)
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