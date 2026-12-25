using AirbaseBakery.Core.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace AirbaseBakery.UI.Pages;

/// <summary>Opening the link only asks. Mail programs open links to check them, and that must not unsubscribe anyone.</summary>
public class UnsubscribeModel(PickupBroadcastService broadcast) : PageModel
{
    [BindProperty(SupportsGet = true)]
    public string? Token { get; set; }

    /// <summary>They unsubscribed before, and someone typed their address to sign up again.</summary>
    [BindProperty(SupportsGet = true)]
    public bool Again { get; set; }

    public bool BackOn { get; private set; }
    public bool LinkWorks { get; private set; }
    public bool Unsubscribed { get; private set; }

    public async Task OnGetAsync() => LinkWorks = await broadcast.IsUnsubscribeLinkAsync(Token);

    public async Task OnPostAgainAsync() => BackOn = await broadcast.SubscribeByTokenAsync(Token ?? string.Empty);

    public async Task OnPostAsync() => Unsubscribed = await broadcast.UnsubscribeByTokenAsync(Token ?? string.Empty);
}
