using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace AirbaseBakery.UI.Infrastructure.TagHelpers;

/// <summary>
/// Every button that removes or deletes something: <c>&lt;button type="submit" trash="Delete Classic Roll"&gt;&lt;/button&gt;</c>.
/// It shows only a trash can. The words are read aloud and shown on hover, and the first one is the answer when
/// <c>data-confirm</c> asks first.
/// </summary>
[HtmlTargetElement("button", Attributes = "trash")]
public sealed class TrashTagHelper(IFileVersionProvider versions) : TagHelper
{
    public required string Trash { get; set; }

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        string? extra = context.AllAttributes["class"]?.Value?.ToString();
        output.Attributes.SetAttribute("class", $"btn btn-outline-danger btn-sm trash-button {extra}".TrimEnd());
        output.Attributes.SetAttribute("aria-label", Trash);
        output.Attributes.SetAttribute("title", Trash);
        var word = new TagBuilder("span");
        word.AddCssClass("visually-hidden");
        word.InnerHtml.Append(Trash.Split(' ')[0]);
        output.Content.SetHtmlContent(
            $"<svg class=\"icon icon-trash\" viewBox=\"0 0 24 24\" width=\"16\" height=\"16\" aria-hidden=\"true\" focusable=\"false\"><use href=\"{IconTagHelper.Link(versions, "trash")}\"></use></svg>");
        output.Content.AppendHtml(word);
    }
}
