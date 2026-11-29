using AirbaseBakery.Core.Services;
using Microsoft.AspNetCore.Mvc;

namespace AirbaseBakery.UI.Controllers;

/// <summary>
/// The owner's calendar subscription feed. Calendar apps fetch it without signing in, so the long random token in
/// the URL is the only credential; the owner can regenerate it from the calendar page to revoke old links.
/// </summary>
[ApiController]
[Route("calendar-feed")]
public class CalendarFeedController(CalendarFeed feed) : ControllerBase
{
    public const string PathPrefix = "/calendar-feed";

    [HttpGet("{token}.ics")]
    public async Task<IActionResult> Get(string token, CancellationToken cancellationToken)
    {
        if (!await feed.IsValidTokenAsync(token, cancellationToken))
        {
            return NotFound();
        }

        Response.Headers.CacheControl = "private, no-store";
        return Content(await feed.BuildAsync(cancellationToken), "text/calendar; charset=utf-8");
    }

    public static string FeedUrl(HttpRequest request, string token) =>
        $"{request.Scheme}://{request.Host}{request.PathBase}{PathPrefix}/{token}.ics";
}