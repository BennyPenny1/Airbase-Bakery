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
