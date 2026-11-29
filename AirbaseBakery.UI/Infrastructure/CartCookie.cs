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
    private Dictionary<int, int>? cached;

    private HttpContext Http => accessor.HttpContext ?? throw new InvalidOperationException("No active HTTP request.");

    public IReadOnlyDictionary<int, int> Read()
    {
        if (cached is not null)
        {
            return cached;
        }

        cached = [];
        if (Http.Request.Cookies.TryGetValue(CookieName, out string? value) && !string.IsNullOrEmpty(value))
        {
            try
            {
                cached = CartLimits.Normalize(
                    JsonSerializer.Deserialize<Dictionary<int, int>>(protector.Unprotect(value)) ?? []);
            }
            catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or JsonException)
            {
                /* tampered or old key: start empty */
            }
        }

        return cached;
    }

    public int ItemCount => Read().Values.Sum();

    public void Add(int productId, int quantity)
    {
        var cart = new Dictionary<int, int>(Read());
        cart[productId] = cart.GetValueOrDefault(productId) + Math.Max(quantity, 1);
        Write(cart);
    }

    public void Set(int productId, int quantity)
    {
        var cart = new Dictionary<int, int>(Read());
        if (quantity <= 0)
        {
            cart.Remove(productId);
        }
        else
        {
            cart[productId] = quantity;
        }

        Write(cart);
    }

    public void Remove(int productId) => Set(productId, 0);

    public void Clear()
    {
        cached = [];
        Http.Response.Cookies.Delete(CookieName);
    }

    private void Write(Dictionary<int, int> cart)
    {
        cached = CartLimits.Normalize(cart);
        if (cached.Count == 0)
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