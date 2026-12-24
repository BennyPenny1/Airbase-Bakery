using System.ComponentModel.DataAnnotations;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Controllers;

/// <summary>Owner-only endpoint for inline storefront copy editing directly on live pages.</summary>
[ApiController]
[Authorize(Roles = Roles.Owner)]
[Route("owner/inline-content")]
public sealed class InlineContentController(StoreDbContext db) : ControllerBase
{
    public sealed record UpdateRequest([Required] string Field, string? Value);

    private static readonly Dictionary<string, (Func<SiteCopy, string?> Getter, Action<SiteCopy, string?> Setter, int MaxLength, bool Required)> FieldMap =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["AnnouncementBar"] = (c => c.AnnouncementBar, (c, v) => c.AnnouncementBar = v, 240, false),
            ["HeroKickerTop"] = (c => c.HeroKickerTop, (c, v) => c.HeroKickerTop = v, 120, false),
            ["HeroHeading"] = (c => c.HeroHeading, (c, v) => c.HeroHeading = v, 160, false),
            ["HeroKickerBottom"] = (c => c.HeroKickerBottom, (c, v) => c.HeroKickerBottom = v, 120, false),
            ["HeroDescription"] = (c => c.HeroDescription, (c, v) => c.HeroDescription = v, 600, false),
            ["MenuIntro"] = (c => c.MenuIntro, (c, v) => c.MenuIntro = v, 600, false),
            ["OrderingHeading"] = (c => c.OrderingHeading, (c, v) => c.OrderingHeading = v, 120, false),
            ["OrderingIntro"] = (c => c.OrderingIntro, (c, v) => c.OrderingIntro = v, 600, false),
            ["Step1Title"] = (c => c.Step1Title, (c, v) => c.Step1Title = v, 120, false),
            ["Step1Body"] = (c => c.Step1Body, (c, v) => c.Step1Body = v, 400, false),
            ["Step2Title"] = (c => c.Step2Title, (c, v) => c.Step2Title = v, 120, false),
            ["Step2Body"] = (c => c.Step2Body, (c, v) => c.Step2Body = v, 400, false),
            ["Step3Title"] = (c => c.Step3Title, (c, v) => c.Step3Title = v, 120, false),
            ["Step3Body"] = (c => c.Step3Body, (c, v) => c.Step3Body = v, 400, false),
            ["Step4Title"] = (c => c.Step4Title, (c, v) => c.Step4Title = v, 120, false),
            ["Step4Body"] = (c => c.Step4Body, (c, v) => c.Step4Body = v, 400, false),
            ["DropAlertsHeading"] = (c => c.DropAlertsHeading, (c, v) => c.DropAlertsHeading = v, 120, false),
            ["DropAlertsBody"] = (c => c.DropAlertsBody, (c, v) => c.DropAlertsBody = v, 600, false),
            ["HomeAboutHeading"] = (c => c.HomeAboutHeading, (c, v) => c.HomeAboutHeading = v ?? string.Empty, 160, true),
            ["HomeAboutBody"] = (c => c.HomeAboutBody, (c, v) => c.HomeAboutBody = v ?? string.Empty, 4000, true),
            ["CatalogHeading"] = (c => c.CatalogHeading, (c, v) => c.CatalogHeading = v, 160, false),
            ["CatalogSubtitle"] = (c => c.CatalogSubtitle, (c, v) => c.CatalogSubtitle = v, 600, false),
            ["AboutKickerTop"] = (c => c.AboutKickerTop, (c, v) => c.AboutKickerTop = v, 120, false),
            ["AboutHeading"] = (c => c.AboutHeading, (c, v) => c.AboutHeading = v ?? string.Empty, 160, true),
            ["AboutKickerBottom"] = (c => c.AboutKickerBottom, (c, v) => c.AboutKickerBottom = v, 120, false),
            ["AboutIntro"] = (c => c.AboutIntro, (c, v) => c.AboutIntro = v ?? string.Empty, 600, true),
            ["AboutBody"] = (c => c.AboutBody, (c, v) => c.AboutBody = v ?? string.Empty, 6000, true),
            ["AboutVerse"] = (c => c.AboutVerse, (c, v) => c.AboutVerse = v, 600, false),
            ["AboutVerseReference"] = (c => c.AboutVerseReference, (c, v) => c.AboutVerseReference = v, 100, false),
            ["Owner1Name"] = (c => c.Owner1Name, (c, v) => c.Owner1Name = v, 120, false),
            ["Owner1Title"] = (c => c.Owner1Title, (c, v) => c.Owner1Title = v, 120, false),
            ["Owner1Bio"] = (c => c.Owner1Bio, (c, v) => c.Owner1Bio = v, 1000, false),
            ["Owner2Name"] = (c => c.Owner2Name, (c, v) => c.Owner2Name = v, 120, false),
            ["Owner2Title"] = (c => c.Owner2Title, (c, v) => c.Owner2Title = v, 120, false),
            ["Owner2Bio"] = (c => c.Owner2Bio, (c, v) => c.Owner2Bio = v, 1000, false),
            ["FooterAbout"] = (c => c.FooterAbout, (c, v) => c.FooterAbout = v ?? string.Empty, 600, true),
            ["FooterVerse"] = (c => c.FooterVerse, (c, v) => c.FooterVerse = v, 600, false),
            ["FooterVerseReference"] = (c => c.FooterVerseReference, (c, v) => c.FooterVerseReference = v, 100, false),
            ["PickupInstructions"] = (c => c.PickupInstructions, (c, v) => c.PickupInstructions = v, 1000, false)
        };

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Update([FromBody] UpdateRequest request, CancellationToken cancellationToken)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.Field) || !FieldMap.TryGetValue(request.Field, out var spec))
        {
            return BadRequest(new { ok = false, error = "Unsupported content field." });
        }

        string? cleaned = string.IsNullOrWhiteSpace(request.Value) ? null : request.Value.Trim();
        if (spec.Required && string.IsNullOrEmpty(cleaned))
        {
            return BadRequest(new { ok = false, error = "This field cannot be empty." });
        }

        if (cleaned is not null && cleaned.Length > spec.MaxLength)
        {
            return BadRequest(new { ok = false, error = $"Keep this text under {spec.MaxLength} characters." });
        }

        SiteCopy? copy = await db.SiteCopy.FirstOrDefaultAsync(c => c.Id == SiteCopy.SettingsId, cancellationToken);
        if (copy is null)
        {
            copy = new SiteCopy { Id = SiteCopy.SettingsId };
            db.SiteCopy.Add(copy);
        }

        spec.Setter(copy, cleaned);
        await db.SaveChangesAsync(cancellationToken);

        return Ok(new { ok = true, field = request.Field, value = cleaned ?? string.Empty });
    }
}
