using AirbaseBakery.Core.Models;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace AirbaseBakery.UI.Pages;

public class AboutModel(SiteCopyReader copy) : PageModel
{
    public SiteCopy Copy { get; private set; } = new();

    public async Task OnGetAsync() => Copy = await copy.GetAsync();
}
