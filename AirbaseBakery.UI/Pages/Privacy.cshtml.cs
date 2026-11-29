using AirbaseBakery.Core.Options;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;

namespace AirbaseBakery.UI.Pages;

/// <summary>Privacy notice. The wording is a template; business details come from the "Privacy" and "Contact" settings.</summary>
public class PrivacyModel(IOptions<PrivacyOptions> privacy, IOptions<ContactOptions> contact) : PageModel
{
    public PrivacyOptions Details => privacy.Value;

    /// <summary>Privacy:Email, else the first email contact channel.</summary>
    public string? Email =>
        !string.IsNullOrWhiteSpace(privacy.Value.Email)
            ? privacy.Value.Email.Trim()
            : contact.Value.Usable.FirstOrDefault(c => c.IsEmail)?.Url.Trim();

    /// <summary>"Airbase Bakery (Jane Doe)" or just the business name.</summary>
    public string Controller =>
        string.IsNullOrWhiteSpace(privacy.Value.OwnerName)
            ? privacy.Value.BusinessName
            : $"{privacy.Value.BusinessName} ({privacy.Value.OwnerName.Trim()})";

    public void OnGet() { }
}