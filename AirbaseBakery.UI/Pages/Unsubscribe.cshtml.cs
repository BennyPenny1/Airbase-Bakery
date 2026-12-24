using AirbaseBakery.Core.Services;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace AirbaseBakery.UI.Pages;

public class UnsubscribeModel(PickupBroadcastService broadcast) : PageModel
{
    public bool Unsubscribed { get; private set; }
    public bool InvalidToken { get; private set; }

    public async Task OnGetAsync(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            InvalidToken = true;
            return;
        }

        Unsubscribed = await broadcast.UnsubscribeByTokenAsync(token);
        InvalidToken = !Unsubscribed;
    }
}
