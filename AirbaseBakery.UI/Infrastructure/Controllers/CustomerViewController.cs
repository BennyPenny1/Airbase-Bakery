using AirbaseBakery.Core.Security;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AirbaseBakery.UI.Controllers;

/// <summary>Takes the owner from the admin tools to the shop, as a customer or to edit it, and back.</summary>
[Route("customer-view")]
[AutoValidateAntiforgeryToken]
public sealed class CustomerViewController : Controller
{
    [HttpPost("start")]
    [Authorize(Roles = Roles.Owner)]
    public IActionResult Start(string? page)
    {
        CustomerViewMiddleware.Start(HttpContext);
        return LocalRedirect(Url.IsLocalUrl(page) ? page : "~/");
    }

    /// <summary>Opens a shop page with the buttons for changing its words and photos.</summary>
    [HttpGet("/edit-site")]
    [Authorize(Roles = Roles.Owner)]
    public IActionResult Edit(string? page)
    {
        AdminModeMiddleware.StartEditing(HttpContext);
        return LocalRedirect(Url.IsLocalUrl(page) ? page : "~/");
    }

    [HttpPost("stop")]
    public IActionResult Stop()
    {
        CustomerViewMiddleware.Stop(HttpContext);
        return LocalRedirect("~/"); // which is the dashboard again for the owner
    }
}
