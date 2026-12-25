using System.Text;
using AirbaseBakery.Core.Options;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>Account links that go out by email, with their one-time code made safe for a web address.</summary>
public static class EmailedLinks
{
    public static string Encode(string code) => WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(code));

    /// <summary>Null when the link was cut short or changed.</summary>
    public static string? Decode(string? code)
    {
        try
        {
            return code is null ? null : Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(code));
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>
    /// Uses the configured site address when there is one: the Host header comes from the visitor, and a forged one
    /// would put someone else's domain in the email.
    /// </summary>
    public static string EmailedAccountLink(this IUrlHelper url, string page, object values, StripeOptions site)
    {
        string link = url.Page(page, null, values, url.ActionContext.HttpContext.Request.Scheme) ?? string.Empty;
        return !string.IsNullOrWhiteSpace(site.PublicOrigin) && Uri.TryCreate(link, UriKind.Absolute, out Uri? parsed)
            ? site.PublicOrigin.TrimEnd('/') + parsed.PathAndQuery
            : link;
    }
}
