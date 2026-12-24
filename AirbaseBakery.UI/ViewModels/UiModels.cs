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

public sealed record SectionHeaderModel(
    string Title,
    string? Note = null,
    string? Lead = null,
    string? TitleId = null,
    string HeadingTag = "h2",
    bool Centered = false,
    ButtonModel? Action = null,
    string? CssClass = null);

public sealed record CardModel(
    string Title,
    string? Copy = null,
    string? ImageUrl = null,
    string? ImageAlt = null,
    string? StepLabel = null,
    string? FooterMeta = null,
    string Accent = "sunflower", // "sunflower" | "butter" | "orange" | "fuchsia" | "ice" | "cyan" | "blush" | "lavender" | "neutral"
    IReadOnlyList<BadgeModel>? Badges = null,
    string? CssClass = null);
