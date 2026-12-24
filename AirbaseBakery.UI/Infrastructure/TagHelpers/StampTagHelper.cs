using AirbaseBakery.Core.Models;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace AirbaseBakery.UI.Infrastructure.TagHelpers;

/// <summary>
/// Round rubber stamp: a word in the middle and two sayings around the ring. The owner edits all three together.
/// </summary>
[HtmlTargetElement("stamp", TagStructure = TagStructure.WithoutEndTag)]
public sealed class StampTagHelper : TagHelper
{
    public required ModelExpression WordFor { get; set; }
    public required ModelExpression TopFor { get; set; }
    public required ModelExpression BottomFor { get; set; }

    [ViewContext]
    [HtmlAttributeNotBound]
    public ViewContext ViewContext { get; set; } = null!;

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        string ringId = $"stamp-ring-{WordFor.SiteCopyField().Key}";

        output.TagName = "div";
        output.TagMode = TagMode.StartTagAndEndTag;
        output.Attributes.SetAttribute("class", "m-stamp");
        output.Attributes.SetAttribute("data-inline-group", string.Empty);
        output.Content
            .AppendHtml(Text("span", WordFor, "m-stamp__word"))
            .AppendHtml($"""
                         <svg class="m-stamp__ring" viewBox="0 0 200 200" aria-hidden="true">
                         <defs><path id="{ringId}" d="M100,100 m-80,0 a80,80 0 1,1 160,0 a80,80 0 1,1 -160,0"/></defs>
                         <text><textPath href="#{ringId}" textLength="490">
                         """)
            .AppendHtml(Text("tspan", TopFor))
            .Append(" · ")
            .AppendHtml(Text("tspan", BottomFor))
            .Append(" ·")
            .AppendHtml("</textPath></text></svg>");
    }

    private IHtmlContent Text(string tagName, ModelExpression expression, string? cssClass = null)
    {
        SiteCopyField field = expression.SiteCopyField();
        var tag = new TagBuilder(tagName);
        foreach ((string name, string value) in field.InlineEditAttributes(ViewContext.HttpContext.User))
        {
            tag.Attributes[name] = value;
        }

        if (cssClass is not null)
        {
            tag.AddCssClass(cssClass);
        }

        tag.InnerHtml.Append(field.Display((string?)expression.Model));
        return tag;
    }
}
