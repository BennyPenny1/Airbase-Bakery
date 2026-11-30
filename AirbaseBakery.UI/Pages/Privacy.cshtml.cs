using AirbaseBakery.Core.Options;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;

namespace AirbaseBakery.UI.Pages;

/// <summary>Privacy notice. The wording is a template; business details come from the "Privacy" and "Contact" settings.</summary>
public class PrivacyModel(IOptions<PrivacyOptions> privacy, IOptions<ContactOptions> contact) : PageModel
{
    public string? Location => contact.Value.Location?.ShortName;
    public string Email => contact.Value.Email;
    public DateTime LastUpdated => privacy.Value.LastUpdated;

    public void OnGet() { }
}