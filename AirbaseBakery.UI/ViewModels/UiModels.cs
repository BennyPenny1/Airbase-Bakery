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
