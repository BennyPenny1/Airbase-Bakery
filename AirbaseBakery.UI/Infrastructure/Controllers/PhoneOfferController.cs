using System.Security.Claims;
using AirbaseBakery.Core.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AirbaseBakery.UI.Controllers;

/// <summary>Remembers that someone answered the "Add it to your phone" bar. Called by app.js.</summary>
[Authorize]
[AutoValidateAntiforgeryToken]
public sealed class PhoneOfferController(PhoneOffer offer) : Controller
{
    [HttpPost("/phone-offer/close")]
    public async Task<IActionResult> Close(CancellationToken cancellationToken)
    {
        await offer.CloseAsync(User.FindFirstValue(ClaimTypes.NameIdentifier)!, cancellationToken);
        return NoContent();
    }
}
