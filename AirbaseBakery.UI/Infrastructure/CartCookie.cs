using System.Text.Json;
using AirbaseBakery.Core.Cart;
using Microsoft.AspNetCore.DataProtection;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>
/// Keeps the shopping cart in an encrypted, HttpOnly cookie, so carts work for guests, survive sign-in, and need no
/// server session state (safe across multiple App Service instances once Data Protection keys are shared). Rolls are
/// kept per pickup date, because each date is paid for and collected as its own order. Prices are never stored here;
/// they are always re-read from the database.
/// </summary>
public sealed class CartCookie(IHttpContextAccessor accessor, IDataProtectionProvider protection)
{
    public const string CookieName = "abk_cart";
    private readonly IDataProtector protector = protection.CreateProtector("AirbaseBakery.Cart.v2");
    private CartState? cached;

    /// <param name="OrderId">The order these exact rolls went to checkout as. Forgotten as soon as the customer changes them.</param>
    /// <param name="Promo">The code applied to this date, so the discount is still there after any other change.</param>
    /// <param name="Switches">The paid order whose offer they asked to replace with it.</param>
    private sealed record Basket(Dictionary<int, int> Items, int? OrderId = null, string? Promo = null, int? Switches = null);

    /// <param name="Notice">What changed by itself since the customer last looked at the cart.</param>
    /// <param name="Moves">Rolls that went to another date since then, as "from to", so what was typed for them can follow.</param>
    private sealed record CartState(SortedDictionary<DateOnly, Basket> Baskets, string? Notice = null, List<string>? Moves = null);

    private HttpContext Http => accessor.HttpContext ?? throw new InvalidOperationException("No active HTTP request.");

    private CartState State => cached ??= ReadCookie();

    public IReadOnlyList<DateOnly> Dates => State.Baskets.Keys.ToList();

    public int ItemCount => State.Baskets.Values.Sum(b => b.Items.Values.Sum());

    public IReadOnlyList<int> OrderIds => State.Baskets.Values.Select(b => b.OrderId).OfType<int>().ToList();

    public IReadOnlyDictionary<int, int> Read(DateOnly date) =>
        State.Baskets.TryGetValue(date, out Basket? basket) ? basket.Items : new Dictionary<int, int>();

    public void Set(DateOnly date, int productId, int quantity) =>
        Replace(date, new Dictionary<int, int>(Read(date)) { [productId] = Math.Max(quantity, 0) });

    /// <summary>Puts these rolls in the cart for a date, in place of what it had. No rolls takes the date out.</summary>
    public void Replace(DateOnly date, IReadOnlyDictionary<int, int> items)
    {
        Dictionary<int, int> wanted = CartLimits.Normalize(items);
        if (wanted.Count == 0)
        {
            State.Baskets.Remove(date);
        }
        else
        {
            State.Baskets[date] = new Basket(wanted, Promo: PromoFor(date), Switches: SwitchesFor(date));
        }

        Save();
    }

    public void Move(DateOnly from, DateOnly to, IReadOnlyDictionary<int, int> items)
    {
        string? promo = PromoFor(from);
        State.Baskets.Remove(from);
        cached = State with { Moves = [.. State.Moves ?? [], $"{Format.Iso(from)} {Format.Iso(to)}"] };
        Replace(to, items);
        SetPromo(to, promo);
    }

    public string? PromoFor(DateOnly date) => State.Baskets.GetValueOrDefault(date)?.Promo;

    public int? SwitchesFor(DateOnly date) => State.Baskets.GetValueOrDefault(date)?.Switches;

    public void SetPromo(DateOnly date, string? code, int? switches = null)
    {
        if (State.Baskets.TryGetValue(date, out Basket? basket) && (basket.Promo, basket.Switches) != (code, switches))
        {
            State.Baskets[date] = basket with { Promo = code, Switches = switches };
            Save();
        }
    }

    public void CheckedOutAs(DateOnly date, int orderId)
    {
        if (State.Baskets.TryGetValue(date, out Basket? basket))
        {
            State.Baskets[date] = basket with { OrderId = orderId };
            Save();
        }
    }

    /// <summary>Takes a date out of the cart once its order is paid. Rolls changed since then are left alone.</summary>
    public void ClearIfCheckedOutAs(int orderId)
    {
        foreach (DateOnly date in Dates.Where(d => State.Baskets[d].OrderId == orderId))
        {
            Replace(date, new Dictionary<int, int>());
        }
    }

    public void AddNotice(string notice)
    {
        cached = State with { Notice = string.Join(" ", new[] { State.Notice, notice }.OfType<string>()) };
        Save();
    }

    /// <summary>The note about what changed, once.</summary>
    public string? TakeNotice()
    {
        string? notice = State.Notice;
        if (notice is not null)
        {
            cached = State with { Notice = null };
            Save();
        }

        return notice;
    }

    /// <summary>The moves since the customer last looked at the cart, once.</summary>
    public IReadOnlyList<string> TakeMoves()
    {
        IReadOnlyList<string> moves = State.Moves ?? [];
        if (moves.Count > 0)
        {
            cached = State with { Moves = null };
            Save();
        }

        return moves;
    }

    private CartState ReadCookie()
    {
        if (Http.Request.Cookies.TryGetValue(CookieName, out string? value) && !string.IsNullOrEmpty(value))
        {
            try
            {
                CartState? saved = JsonSerializer.Deserialize<CartState>(protector.Unprotect(value));
                if (saved?.Baskets is not null)
                {
                    return saved;
                }
            }
            catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or JsonException)
            {
                /* tampered or old: start empty */
            }
        }

        return new CartState([]);
    }

    private void Save()
    {
        if (Http.Response.HasStarted)
        {
            return;
        }

        if (State.Baskets.Count == 0 && State.Notice is null)
        {
            Http.Response.Cookies.Delete(CookieName);
            return;
        }

        Http.Response.Cookies.Append(
            CookieName,
            protector.Protect(JsonSerializer.Serialize(State)),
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
