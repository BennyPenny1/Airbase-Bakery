using System.Net;
using AirbaseBakery.Core.Images;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;

namespace AirbaseBakery.Core.Email;

/// <summary>What makes an email look like the site: its logo (null shows only the name), its colors and its tagline.</summary>
public sealed record EmailLook(string? LogoUrl, SitePalette Colors, string Tagline)
{
    /// <summary>A season's drawing, from the same place as the logo. Null when mail apps couldn't load it.</summary>
    public string? SeasonArt(string? seasonKey) =>
        seasonKey is null || LogoUrl is null ? null
        : $"{LogoUrl[..LogoUrl.IndexOf(EmailBrand.LogoPath, StringComparison.Ordinal)]}/brand/season/{seasonKey}.png?v={BrandArt.SeasonVersion(Colors)}";
}

/// <summary>
/// The one frame every customer email shares: logo, bakery name, message, footer. Mail apps ignore stylesheets,
/// so styles are inline and the outer frame is a table.
/// </summary>
public static class EmailLayout
{
    // Colors are written by name and filled in by Render, so every helper follows the site's theme.
    private const string Ink = "%ink%";
    private const string Paper = "%paper%";
    private const string Accent = "%accent%";
    private const string Rule = "%rule%";
    private const string Muted = "%muted%";
    private const string Panel = "%panel%";
    private const string AccentPanel = "%accent-panel%";
    private const string BodyFont = "'Radio Canada Big',Arial,sans-serif";
    private const string HeadingFont = "'Brygada 1918',Georgia,serif";
    private const string ButtonText = "text-decoration:none;font-weight:700;letter-spacing:0.06em;text-transform:uppercase;font-size:13px;";
    private const string SmallLabel = "font-size:12px;font-weight:700;letter-spacing:0.06em;text-transform:uppercase;";

    /// <param name="look">The logo, colors and tagline.</param>
    /// <param name="heading">Plain text; encoded here.</param>
    /// <param name="bodyHtml">Finished HTML, built from the helpers below.</param>
    /// <param name="footerHtml">Finished HTML for the small print, or null for none.</param>
    /// <param name="artUrl">Optional season's drawing right under the logo.</param>
    /// <param name="photoUrl">Optional photo above the message, shown whole: mail apps disagree on how to crop.</param>
    public static string Render(
        EmailLook look,
        string heading,
        string bodyHtml,
        string? footerHtml = null,
        string? photoUrl = null,
        string? artUrl = null)
    {
        // The name sits beside the logo, so an empty alt keeps mail apps that block images tidy.
        string logo = look.LogoUrl is null
            ? string.Empty
            : $"""<td style="padding:0 14px 0 0;"><img src="{Encode(look.LogoUrl)}" alt="" width="52" height="52" style="display:block;width:52px;height:52px;border:0;border-radius:50%;"/></td>""";
        string photo = photoUrl is null
            ? string.Empty
            : $"""<tr><td style="padding:0;"><img src="{Encode(photoUrl)}" alt="" width="600" style="display:block;width:100%;height:auto;border:0;"/></td></tr>""";
        string art = artUrl is null
            ? string.Empty
            : $"""<tr><td style="padding:0;border-bottom:1.5px solid {Ink};"><img src="{Encode(artUrl)}" alt="" width="600" style="display:block;width:100%;height:auto;border:0;"/></td></tr>""";
        string footer = string.IsNullOrEmpty(footerHtml)
            ? string.Empty
            : $"""<tr><td style="padding:16px 28px;border-top:1px solid {Rule};font-size:12px;line-height:1.5;color:{Muted};">{footerHtml}</td></tr>""";

        string html = $"""
            <!DOCTYPE html>
            <html lang="en">
            <head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"></head>
            <body style="margin:0;padding:0;background:{Panel};">
            <table role="presentation" width="100%" cellspacing="0" cellpadding="0" style="background:{Panel};">
              <tr><td align="center" style="padding:24px 12px;">
                <table role="presentation" width="600" cellspacing="0" cellpadding="0" style="width:100%;max-width:600px;background:{Paper};border:1.5px solid {Ink};color:{Ink};font-family:{BodyFont};text-align:left;">
                  <tr><td style="background:{Ink};padding:18px 28px;">
                    <table role="presentation" cellspacing="0" cellpadding="0"><tr>
                      {logo}
                      <td style="color:{Paper};">
                        <div style="font-family:{HeadingFont};font-size:22px;font-weight:700;">Airbase Bakery</div>
                        <div style="font-family:{BodyFont};font-size:12px;margin-top:2px;">{Encode(look.Tagline)}</div>
                      </td>
                    </tr></table>
                  </td></tr>
                  {art}
                  {photo}
                  <tr><td style="padding:28px;font-size:15px;line-height:1.55;">
                    <h1 style="margin:0 0 14px;font-family:{HeadingFont};font-size:26px;line-height:1.2;">{Encode(heading)}</h1>
                    {bodyHtml}
                  </td></tr>
                  {footer}
                </table>
              </td></tr>
            </table>
            </body>
            </html>
            """;
        SitePalette colors = look.Colors;
        return html
            .Replace(Ink, colors.Primary)
            .Replace(Paper, colors.Surface)
            .Replace(Accent, colors.ReadableAccent)
            .Replace(AccentPanel, colors.AccentPanel)
            .Replace(Rule, colors.SoftRule)
            .Replace(Muted, colors.Muted)
            .Replace(Panel, colors.Panel);
    }

    public static string Encode(string? text) => WebUtility.HtmlEncode(text ?? string.Empty);

    /// <summary>Typed text as HTML, with its line breaks kept.</summary>
    public static string Lines(string text) => Encode(text.Trim()).Replace("\r", string.Empty).Replace("\n", "<br/>");

    public static string Paragraph(string text) => $"""<p style="margin:0 0 16px;">{Lines(text)}</p>""";

    public static string Button(string url, string label) =>
        $"""<p style="margin:22px 0 0;"><a href="{Encode(url)}" style="display:inline-block;padding:12px 20px;background:{Ink};color:{Paper};{ButtonText}">{Encode(label)}</a></p>""";

    /// <summary>The pickup, as the thing to see first: the day set large, with the time, place and how to pick up under it.</summary>
    public static string Pickup(string label, string day, string? hours, string? where, string? mapUrl, string? instructions)
    {
        string? place = where is null ? null : Lines(where) + (mapUrl is null ? null : $"""<br/>{Link(mapUrl, "Open in Maps")}""");
        (string Label, string? Html)[] rows = [("Time", hours is null ? null : Lines(hours)), ("Where", place), ("How", string.IsNullOrWhiteSpace(instructions) ? null : Lines(instructions))];
        string facts = string.Concat(rows.Where(r => r.Html is not null).Select((r, i) => FactRow(r.Label, r.Html!, i > 0)));
        return $"""
            <table role="presentation" width="100%" cellspacing="0" cellpadding="0" style="margin:6px 0 26px;border-collapse:collapse;border:1.5px solid {Ink};">
              <tr><td colspan="2" style="padding:16px 18px;background:{AccentPanel};{(facts.Length == 0 ? null : $"border-bottom:1.5px solid {Ink};")}">
                <div style="{SmallLabel}color:{Accent};">{Encode(label)}</div>
                <div style="margin-top:4px;font-family:{HeadingFont};font-size:25px;line-height:1.2;">{Day(day)}</div>
              </td></tr>
              {facts}
            </table>
            """;
    }

    /// <summary>"Wednesday, January 6, 2027": on a narrow phone it breaks after the weekday and nowhere else.</summary>
    private static string Day(string day)
    {
        int comma = day.IndexOf(", ", StringComparison.Ordinal);
        return comma < 0 ? Encode(day) : $"""{Encode(day[..(comma + 1)])} <span style="white-space:nowrap;">{Encode(day[(comma + 2)..])}</span>""";
    }

    private static string FactRow(string label, string html, bool hasLine)
    {
        string line = hasLine ? $"border-top:1px solid {Rule};" : string.Empty;
        return $"""<tr><td width="44" style="width:44px;padding:11px 0 11px 18px;{line}font-size:13px;color:{Muted};vertical-align:top;">{Encode(label)}</td><td style="padding:11px 14px 11px 12px;{line}font-size:14px;vertical-align:top;">{html}</td></tr>""";
    }

    /// <summary>The one thing to do and by when, with its button. The strongest block of the message, so only one in an email.</summary>
    public static string Deadline(string label, string day, string note, string url, string button) => $"""
        <table role="presentation" width="100%" cellspacing="0" cellpadding="0" style="margin:26px 0 18px;">
          <tr><td style="padding:20px 18px;background:{Ink};color:{Paper};">
            <div style="{SmallLabel}">{Encode(label)}</div>
            <div style="margin:4px 0 6px;font-family:{HeadingFont};font-size:22px;line-height:1.2;">{Day(day)}</div>
            <div style="font-size:13px;">{Encode(note)}</div>
            <a href="{Encode(url)}" style="display:block;margin-top:16px;padding:14px 20px;background:{Paper};color:{Ink};text-align:center;{ButtonText}">{Encode(button)}</a>
          </td></tr>
        </table>
        """;

    /// <summary>A bordered note with a bold label, such as a message or a refund.</summary>
    public static string Note(string label, string text) =>
        $"""<div style="margin:0 0 18px;padding:12px 16px;border:1.5px solid {Ink};background:{Panel};font-size:14px;"><strong>{Encode(label)}</strong><br/>{Lines(text)}</div>""";

    /// <summary>The code a customer needs, set large so it is easy to read out or copy.</summary>
    public static string Code(string label, string code, string hint) => $"""
        <div style="margin:0 0 18px;padding:16px;border:1.5px solid {Accent};background:{AccentPanel};">
          <div style="font-size:12px;font-weight:700;">{Encode(label)}</div>
          <div style="font-size:24px;font-weight:700;letter-spacing:0.08em;font-family:monospace;margin:4px 0 6px;">{Encode(code)}</div>
          <div style="font-size:13px;">{Encode(hint)}</div>
        </div>
        """;

    /// <summary>Two columns: what it is, and its price or quantity. The last row can be a bold total.</summary>
    public static string Table(IEnumerable<(string Label, string Value)> rows, (string Label, string Value)? total = null)
    {
        List<(string Label, string Value)> all = rows.ToList();
        // The total brings its own, stronger line.
        string Line(int row) => total is not null && row == all.Count - 1 ? string.Empty : $"border-bottom:1px solid {Rule};";
        string cells = string.Concat(all.Select((r, i) =>
            $"""<tr><td style="padding:8px 0;{Line(i)}">{Lines(r.Label)}</td><td style="padding:8px 0;{Line(i)}text-align:right;white-space:nowrap;">{Encode(r.Value)}</td></tr>"""));
        string sum = total is { } t
            ? $"""<tr><td style="padding:12px 0 0;border-top:1.5px solid {Ink};{SmallLabel}">{Encode(t.Label)}</td><td style="padding:12px 0 0;border-top:1.5px solid {Ink};text-align:right;white-space:nowrap;font-family:{HeadingFont};font-size:22px;line-height:1.2;">{Encode(t.Value)}</td></tr>"""
            : string.Empty;
        return $"""<table role="presentation" width="100%" cellspacing="0" cellpadding="0" style="margin:0 0 18px;border-collapse:collapse;font-size:14px;">{cells}{sum}</table>""";
    }

    /// <summary>Short answers such as when and where, each beside its label, with a line above and below.</summary>
    public static string Facts(IEnumerable<(string Label, string Value)> rows)
    {
        string cells = string.Concat(rows.Select(r =>
            $"""<tr><td width="76" style="width:76px;padding:9px 12px 9px 0;border-bottom:1px solid {Rule};font-size:13px;color:{Muted};vertical-align:top;">{Encode(r.Label)}</td><td style="padding:9px 0;border-bottom:1px solid {Rule};vertical-align:top;">{Lines(r.Value)}</td></tr>"""));
        return $"""<table role="presentation" width="100%" cellspacing="0" cellpadding="0" style="margin:0 0 24px;border-collapse:collapse;border-top:1.5px solid {Ink};font-size:14px;">{cells}</table>""";
    }

    /// <summary>A small heading inside the message, with an optional quiet line under it.</summary>
    public static string Subheading(string text, string? note = null) =>
        $"""<h2 style="margin:0 0 4px;font-family:{HeadingFont};font-size:18px;line-height:1.3;">{Encode(text)}</h2>""" +
        (note is null ? null : $"""<p style="margin:0 0 4px;font-size:13px;color:{Muted};">{Encode(note)}</p>""");

    public static string Link(string url, string label) =>
        $"""<a href="{Encode(url)}" style="color:{Ink};">{Encode(label)}</a>""";
}
