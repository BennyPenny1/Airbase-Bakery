using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace AirbaseBakery.UI.Infrastructure.TagHelpers;

/// <summary>
/// Renders a vector icon from the shared <c>/img/icons.svg</c> sprite, or the
/// owner's own logo: the main one for <c>brand-mark</c>, the wide one (or else the main one) for <c>brand-wings</c>.
/// </summary>
[HtmlTargetElement("icon", TagStructure = TagStructure.WithoutEndTag)]
public sealed class IconTagHelper(
    SiteThemeReader themeReader,
    IFileVersionProvider fileVersionProvider) : TagHelper
{
    /// <summary>Uploaded wide logos are three times as wide as they are tall; the theme page crops them to it.</summary>
    public const int WideLogoAspect = 3;

    private const string SpritePath = "/img/icons.svg";

    private static readonly Dictionary<string, string> ViewBoxes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["brand-mark"] = "0 0 64 64",
        ["brand-wings"] = "0 0 184 51",
        ["cart"] = "0 0 24 24",
        ["custom-roll"] = "0 0 64 64",
        ["cinnamon-roll"] = "0 0 200 200"
    };

    internal static string Link(IFileVersionProvider versions, string icon) => $"{versions.AddFileVersionToPath(string.Empty, SpritePath)}#{icon}";

    /// <summary>Symbol id inside <c>/img/icons.svg</c> (e.g. <c>brand-mark</c>, <c>cart</c>, <c>custom-roll</c>).</summary>
    [HtmlAttributeName("name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>Optional CSS classes applied to the rendered <c>&lt;svg&gt;</c> or <c>&lt;img&gt;</c>.</summary>
    [HtmlAttributeName("class")]
    public string? CssClass { get; set; }

    /// <summary>Optional pixel width and height.</summary>
    [HtmlAttributeName("size")]
    public int? Size { get; set; }

    /// <summary>Optional accessible label; when omitted the icon is marked decorative (<c>aria-hidden="true"</c>).</summary>
    [HtmlAttributeName("label")]
    public string? Label { get; set; }

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        string iconName = (Name ?? string.Empty).Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(iconName))
        {
            output.SuppressOutput();
            return;
        }

        if (iconName is "brand-mark" or "brand-wings")
        {
            ResolvedTheme resolved = await themeReader.GetAsync();
            string? wideUrl = iconName == "brand-wings" ? resolved.WideLogoUrl : null;
            string? logoUrl = wideUrl ?? resolved.LogoUrl;
            if (!string.IsNullOrWhiteSpace(logoUrl))
            {
                output.TagName = "img";
                output.TagMode = TagMode.SelfClosing;
                string imgClass = string.IsNullOrWhiteSpace(CssClass)
                    ? "brand-mark brand-mark-image"
                    : $"{CssClass} brand-mark-image";
                output.Attributes.SetAttribute("class", imgClass);
                output.Attributes.SetAttribute("src", logoUrl);
                output.Attributes.SetAttribute("alt", Label ?? string.Empty);
                if (Size is int width)
                {
                    // A round logo in a wide spot is drawn smaller, so it doesn't tower over the page.
                    int imgWidth = iconName == "brand-wings" && wideUrl is null ? width * 3 / 5 : width;
                    output.Attributes.SetAttribute("width", imgWidth);
                    output.Attributes.SetAttribute("height", wideUrl is null ? imgWidth : imgWidth / WideLogoAspect);
                }

                return;
            }
        }

        string viewBox = ViewBoxes.GetValueOrDefault(iconName, "0 0 24 24");
        string svgClass = string.IsNullOrWhiteSpace(CssClass)
            ? $"icon icon-{iconName}"
            : $"icon icon-{iconName} {CssClass}";

        output.TagName = "svg";
        output.TagMode = TagMode.StartTagAndEndTag;
        output.Attributes.SetAttribute("class", svgClass);
        output.Attributes.SetAttribute("viewBox", viewBox);

        if (Size is int px)
        {
            output.Attributes.SetAttribute("width", px);
            output.Attributes.SetAttribute("height", iconName == "brand-wings" ? px * 51 / 184 : px);
        }

        if (string.IsNullOrWhiteSpace(Label))
        {
            output.Attributes.SetAttribute("aria-hidden", "true");
            output.Attributes.SetAttribute("focusable", "false");
        }
        else
        {
            output.Attributes.SetAttribute("role", "img");
            output.Attributes.SetAttribute("aria-label", Label);
        }

        output.Content.SetHtmlContent($"<use href=\"{Link(fileVersionProvider, iconName)}\"></use>");
    }
}
