using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace AirbaseBakery.UI.Pages;

[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
[IgnoreAntiforgeryToken]
public class ErrorModel : PageModel
{
    public string? RequestId { get; set; }

    public bool ShowRequestId => !string.IsNullOrEmpty(RequestId);

    public bool IsMissingPage { get; private set; }

    public bool IsTooManyTries { get; private set; }

    /// <summary>A refused form ends up here as a POST.</summary>
    public void OnPost(int? code) => OnGet(code);

    public void OnGet(int? code)
    {
        IsMissingPage = code == StatusCodes.Status404NotFound;
        IsTooManyTries = code == StatusCodes.Status429TooManyRequests;
        if (IsMissingPage || IsTooManyTries)
        {
            return;
        }

        RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier;
    }
}