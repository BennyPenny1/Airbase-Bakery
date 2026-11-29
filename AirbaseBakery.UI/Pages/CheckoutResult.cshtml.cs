using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace AirbaseBakery.UI.Pages;

/// <summary>Stripe redirects here. The redirect itself never confirms payment; only the verified webhook does.</summary>
public class CheckoutResultModel(CartCookie cart) : PageModel
{
    public bool Cancelled { get; private set; }

    public void OnGet(bool cancelled = false)
    {
        Cancelled = cancelled;
        if (!cancelled)
        {
            cart.Clear();
        }
    }
}