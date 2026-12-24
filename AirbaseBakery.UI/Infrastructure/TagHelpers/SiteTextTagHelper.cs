using AirbaseBakery.Core.Models;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace AirbaseBakery.UI.Infrastructure.TagHelpers;

/// <summary>
/// Fills an element with owner-editable text, e.g. <c>&lt;h1 site-text-for="Copy.HeroHeading"&gt;&lt;/h1&gt;</c>.
/// The owner can also edit it on the page.
/// </summary>
[HtmlTargetElement(Attributes = AttributeName)]
public sealed class SiteTextTagHelper : TagHelper
{
    private const string AttributeName = "site-text-for";

    [HtmlAttributeName(AttributeName)]
    public required ModelExpression For { get; set; }

    [ViewContext]
    [HtmlAttributeNotBound]
    public ViewContext ViewContext { get; set; } = null!;

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        SiteCopyField field = For.SiteCopyField();
        output.Content.SetContent(field.Display((string?)For.Model));
        foreach ((string name, string value) in field.InlineEditAttributes(ViewContext.HttpContext.User))
        {
            output.Attributes.SetAttribute(name, value);
        }
    }
}
