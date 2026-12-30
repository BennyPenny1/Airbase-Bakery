using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace AirbaseBakery.UI.Infrastructure.TagHelpers;

/// <summary>What a page puts around the shared boxes of <c>_MessageEditor</c>.</summary>
public sealed class MessageEditorParts
{
    public IHtmlContent? Above { get; set; }

    public IHtmlContent? Below { get; set; }

    public IHtmlContent? Note { get; set; }

    public bool InPanel { get; init; }
}

/// <summary>
/// Everything needed to write a message to customers: its boxes, the email and phone previews, and their script, e.g.
/// <c>&lt;message-editor for="Input.Words"/&gt;</c>. What only one page has, such as photos, goes between the tags and
/// shows under the boxes; <c>&lt;message-above&gt;</c> shows over them, and <c>&lt;message-note&gt;</c> over the preview.
/// The form needs a <c>data-preview</c> address, and its own script starts <c>emailPreview</c>.
/// </summary>
[HtmlTargetElement("message-editor", TagStructure = TagStructure.NormalOrSelfClosing)]
public sealed class MessageEditorTagHelper(IHtmlHelper html) : TagHelper
{
    public required ModelExpression For { get; set; }

    public EmailWordsOptions Options { get; set; } = new();

    /// <summary>Puts the boxes in a panel of their own, for a page that isn't one already.</summary>
    public bool Panel { get; set; }

    [ViewContext]
    [HtmlAttributeNotBound]
    public ViewContext ViewContext { get; set; } = null!;

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        var parts = new MessageEditorParts { InPanel = Panel };
        context.Items[typeof(MessageEditorParts)] = parts;
        TagHelperContent below = await output.GetChildContentAsync();
        parts.Below = below.IsEmptyOrWhiteSpace ? null : below;

        var data = new ViewDataDictionary<EmailWordsInput>(ViewContext.ViewData, (EmailWordsInput)For.Model)
        {
            ["MessageEditor"] = parts,
            ["EmailWords"] = Options
        };
        data.TemplateInfo.HtmlFieldPrefix = ViewContext.ViewData.TemplateInfo.GetFullHtmlFieldName(For.Name);
        ((IViewContextAware)html).Contextualize(ViewContext);
        output.TagName = null;
        output.Content.SetHtmlContent(await html.PartialAsync("_MessageEditor", For.Model, data));
    }
}

/// <summary>A page's own content over the boxes or over the preview of a <c>&lt;message-editor&gt;</c>.</summary>
[HtmlTargetElement("message-above", ParentTag = "message-editor")]
[HtmlTargetElement("message-note", ParentTag = "message-editor")]
public sealed class MessageEditorSlotTagHelper : TagHelper
{
    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        var parts = (MessageEditorParts)context.Items[typeof(MessageEditorParts)];
        TagHelperContent content = await output.GetChildContentAsync();
        if (context.TagName == "message-above")
        {
            parts.Above = content;
        }
        else
        {
            parts.Note = content;
        }

        output.SuppressOutput();
    }
}
