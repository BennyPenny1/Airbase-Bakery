using System.Text.Encodings.Web;
using System.Text.Json;
using AirbaseBakery.Core.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace AirbaseBakery.UI.Areas.Identity.Pages.Account.Manage;

/// <summary>Lets a customer take a copy of what their account holds, or go on to delete it.</summary>
public class PersonalDataModel(UserManager<IdentityUser> userManager, AccountData accountData) : PageModel
{
    private static readonly JsonSerializerOptions Readable = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping // names stay readable; this is a download, never a page
    };

    public async Task<IActionResult> OnGetAsync() => await userManager.GetUserAsync(User) is null ? NotFound() : Page();

    public async Task<IActionResult> OnPostDownloadAsync()
    {
        if (await userManager.GetUserAsync(User) is not { } user)
        {
            return NotFound();
        }

        Response.Headers.CacheControl = "no-store";
        return File(
            JsonSerializer.SerializeToUtf8Bytes(await accountData.CopyAsync(user), Readable),
            "application/json",
            "my-airbase-bakery-data.json");
    }
}
