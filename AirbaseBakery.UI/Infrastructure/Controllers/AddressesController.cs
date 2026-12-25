using System.Text.Json;
using AirbaseBakery.Core.Security;
using AirbaseBakery.Core.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AirbaseBakery.UI.Controllers;

/// <summary>Address suggestions for the owner's pickup forms. Going through the site keeps the map key off the page.</summary>
[ApiController]
[Authorize(Roles = Roles.Owner)]
[Route("owner/addresses")]
public sealed class AddressesController(AddressSearch addresses, ILogger<AddressesController> logger) : ControllerBase
{
    [HttpGet]
    [ResponseCache(NoStore = true)]
    public async Task<IActionResult> Find(string? q, CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await addresses.FindAsync(q, cancellationToken));
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested &&
                                          exception is HttpRequestException or JsonException or KeyNotFoundException or OperationCanceledException)
        {
            logger.LogWarning(exception, "Address search failed");
            return StatusCode(StatusCodes.Status502BadGateway);
        }
    }
}
