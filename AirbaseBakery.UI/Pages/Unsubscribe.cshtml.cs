using AirbaseBakery.Core.Services;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace AirbaseBakery.UI.Pages;

public class UnsubscribeModel(PickupBroadcastService broadcast) : PageModel
{
    public bool Unsubscribed { get; private set; }

    public async Task OnGetAsync(string? token)
    {
        Unsubscribed = !string.IsNullOrWhiteSpace(token) && await broadcast.UnsubscribeByTokenAsync(token);
    }
}
