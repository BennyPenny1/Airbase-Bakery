using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using System.Text;
using AirbaseBakery.Core.Options;

namespace AirbaseBakery.UI.Controllers;

/// <summary>Tells search engines which pages are public.</summary>
[ApiController]
public class SearchEngineController(IOptions<StripeOptions> site) : ControllerBase
{
    private static readonly string[] PublicPages = ["", "Catalog", "CustomRequest", "About", "Contact", "Privacy"];

    [HttpGet("/robots.txt")]
    public ContentResult Robots() => Content(
        "User-agent: *\n" +
        "Disallow: /Owner\nDisallow: /Identity\nDisallow: /Orders\nDisallow: /Cart\nDisallow: /Checkout\nDisallow: /CustomOrder/\nDisallow: /Messages\n" +
        $"Sitemap: {Origin(Request, site.Value)}/sitemap.xml\n",
        "text/plain; charset=utf-8");

    [HttpGet("/sitemap.xml")]
    public ContentResult Sitemap()
    {
        string origin = System.Security.SecurityElement.Escape(Origin(Request, site.Value));
        var xml = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<urlset xmlns=\"http://www.sitemaps.org/schemas/sitemap/0.9\">\n");
        foreach (string page in PublicPages)
        {
            xml.Append("  <url><loc>").Append(origin).Append('/').Append(page).Append("</loc></url>\n");
        }

        return Content(xml.Append("</urlset>\n").ToString(), "application/xml; charset=utf-8");
    }

    /// <summary>For links in emails and codes, so they lead to the real address wherever the owner happens to be working.</summary>
    public static string Origin(HttpRequest request) =>
        Origin(request, request.HttpContext.RequestServices.GetRequiredService<IOptions<StripeOptions>>().Value);

    /// <summary>The configured public address, or the one this request used when none is set.</summary>
    public static string Origin(HttpRequest request, StripeOptions site) =>
        string.IsNullOrWhiteSpace(site.PublicOrigin) ? $"{request.Scheme}://{request.Host}" : site.PublicOrigin.TrimEnd('/');
}
