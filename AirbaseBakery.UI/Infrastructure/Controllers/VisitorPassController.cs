using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace AirbaseBakery.UI.Controllers;

/// <summary>Opens the owner's private link. A wrong or old one goes to the home page, so to the closed sign.</summary>
public sealed class VisitorPassController(StoreConfigReader storeConfig) : Controller
{
    [HttpGet(VisitorPass.PathPrefix + "/{token}")]
    public async Task<IActionResult> Open(string token, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        if ((await storeConfig.GetAsync(cancellationToken)).VisitorPassToken is { } current && VisitorPass.Matches(token, current))
        {
            VisitorPass.Give(HttpContext, current);
        }

        return LocalRedirect("~/");
    }
}
