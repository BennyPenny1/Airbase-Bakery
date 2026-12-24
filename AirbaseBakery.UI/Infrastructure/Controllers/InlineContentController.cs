using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Security;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AirbaseBakery.UI.Controllers;

/// <summary>Owner-only endpoint for editing storefront text directly on live pages.</summary>
[ApiController]
[Authorize(Roles = Roles.Owner)]
[Route("owner/inline-content")]
public sealed class InlineContentController(StoreDbContext db, SiteCopyReader siteCopy) : ControllerBase
{
    /// <summary>New text by field key. Every field is saved, or none is.</summary>
    public sealed record UpdateRequest(Dictionary<string, string?> Fields);

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Update([FromBody] UpdateRequest request, CancellationToken cancellationToken)
    {
        SiteCopy copy = await siteCopy.GetForEditAsync(cancellationToken);
        var shown = new Dictionary<string, string>();
        foreach ((string key, string? value) in request.Fields)
        {
            if (!SiteCopyField.All.TryGetValue(key, out SiteCopyField? field))
            {
                return BadRequest(new { error = "Unsupported content field." });
            }

            if (field.Validate(value) is { } error)
            {
                return BadRequest(new { error });
            }

            field.Set(copy, value);
            shown[key] = field.Display(value);
        }

        await db.SaveChangesAsync(cancellationToken);
        return Ok(new { fields = shown });
    }
}
