using AirbaseBakery.Core.Security;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AirbaseBakery.UI.Controllers;

/// <summary>Switches the owner between their own view and a customer's (<see cref="CustomerViewMiddleware"/>).</summary>
[Route("customer-view")]
[AutoValidateAntiforgeryToken]
public sealed class CustomerViewController : Controller
{
    [HttpPost("start")]
    [Authorize(Roles = Roles.Owner)]
    public IActionResult Start()
    {
        CustomerViewMiddleware.Start(HttpContext);
        return LocalRedirect("~/");
    }

    [HttpPost("stop")]
    public IActionResult Stop(string? returnUrl)
    {
        CustomerViewMiddleware.Stop(HttpContext);
        return LocalRedirect(Url.IsLocalUrl(returnUrl) ? returnUrl : "~/");
    }
}
