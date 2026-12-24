using AirbaseBakery.Core.Models;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace AirbaseBakery.UI.Infrastructure.TagHelpers;

/// <summary>
/// Label, input, and optional hint for one <see cref="SiteCopy"/> field, e.g.
/// <c>&lt;site-copy-input for="Copy.HeroHeading"&gt;Hint&lt;/site-copy-input&gt;</c>.
/// The label, length limit, and example text come from the field itself.
/// </summary>
[HtmlTargetElement("site-copy-input")]
public sealed class SiteCopyInputTagHelper(IHtmlGenerator html) : TagHelper
{
    public required ModelExpression For { get; set; }

    /// <summary>Visible lines when the field is multiline.</summary>
    public int Rows { get; set; } = 2;

    [ViewContext]
    [HtmlAttributeNotBound]
    public ViewContext ViewContext { get; set; } = null!;

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        SiteCopyField field = For.SiteCopyField();
        var attributes = new Dictionary<string, object?>
        {
            ["class"] = "form-control",
            ["maxlength"] = field.MaxLength,
            ["placeholder"] = field.DefaultText,
        };
        if (field.IsRequired)
        {
            attributes["required"] = "required";
        }

        TagBuilder input = field.IsMultiline
            ? html.GenerateTextArea(ViewContext, For.ModelExplorer, For.Name, Rows, 0, attributes)
            : html.GenerateTextBox(ViewContext, For.ModelExplorer, For.Name, For.Model, null, attributes);
        TagHelperContent hint = await output.GetChildContentAsync();

        output.TagName = "div";
        output.TagMode = TagMode.StartTagAndEndTag;
        output.Content.AppendHtml(
            html.GenerateLabel(ViewContext, For.ModelExplorer, For.Name, field.Label, new { @class = "form-label" }));
        output.Content.AppendHtml(input);
        if (!hint.IsEmptyOrWhiteSpace)
        {
            output.Content.AppendHtml("<div class=\"form-text\">").AppendHtml(hint).AppendHtml("</div>");
        }
    }
}
