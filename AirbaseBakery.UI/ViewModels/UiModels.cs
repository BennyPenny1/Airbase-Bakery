namespace AirbaseBakery.UI.ViewModels;

public sealed record ButtonModel(
    string Label,
    string Variant = "primary", // "primary" | "secondary" | "outline"
    string? AspPage = null,
    string? AspArea = null,
    string? AspPageHandler = null,
    string? AspFragment = null,
    Dictionary<string, string>? RouteValues = null,
    string? Href = null,
    string Type = "button",
    bool Block = false,
    bool Disabled = false,
    string? Id = null,
    string? CssClass = null,
    string? ConfirmMessage = null,
    string? AriaLabel = null);

public sealed record BadgeModel(
    string Text,
    string Variant = "cyan", // "cyan" | "dark" | "primary" | "sunflower" | "orange" | "wine" | "blush" | "burst"
    string? CssClass = null,
    string? IconName = null);

/// <summary>The joined buttons that switch between the views of one page, or the pages of one section, for <c>_PageTabs</c>.</summary>
public sealed record PageTabs(string Label, params IReadOnlyList<PageTab> Tabs);

/// <param name="Count">Shown beside the words when it isn't zero.</param>
/// <param name="CountStyle">"is-sage" or "is-muted", for a count that isn't waiting on anyone.</param>
public sealed record PageTab(string Text, string? Url, bool IsCurrent, int Count = 0, string? CountStyle = null);

/// <summary>The top of a page under Account, for <c>_AccountHeader</c>.</summary>
/// <param name="Current">The words of the tab that is open.</param>
/// <param name="Action">A button beside the heading.</param>
public sealed record AccountHeader(string Current, (string Text, string? Url)? Action = null);

/// <summary>The owner's own words for a phone notification, for <c>_EmailPreview</c>.</summary>
/// <param name="Prefix">The form's input, such as "Input".</param>
/// <param name="IsOn">Whether it is also shown on phones.</param>
public sealed record PhoneWords(string Prefix, string? Title, string? Text, bool IsOn);

/// <summary>A color to pick or type, for <c>_ColorPicker</c>.</summary>
/// <param name="Name">The form field that gets the code, such as <c>#1B2F4B</c>.</param>
/// <param name="Label">What it colors, such as "Text color". It is also the pop-up's heading.</param>
public sealed record ColorPicker(string Name, string Label, string Value);
