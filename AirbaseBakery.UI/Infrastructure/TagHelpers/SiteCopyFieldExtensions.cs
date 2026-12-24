using System.Globalization;
using System.Security.Claims;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Security;
using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace AirbaseBakery.UI.Infrastructure.TagHelpers;

internal static class SiteCopyFieldExtensions
{
    /// <summary>The field behind an expression such as <c>Copy.HeroHeading</c>.</summary>
    public static SiteCopyField SiteCopyField(this ModelExpression expression) =>
        Core.Models.SiteCopyField.All[expression.Metadata.PropertyName!];

    /// <summary>What <c>inline-editor.js</c> needs to edit the field on the page; empty for everyone but the owner.</summary>
    public static IEnumerable<KeyValuePair<string, string>> InlineEditAttributes(
        this SiteCopyField field,
        ClaimsPrincipal user) =>
        user.IsInRole(Roles.Owner)
            ?
            [
                new("data-inline-field", field.Key),
                new("data-inline-label", field.Label),
                new("data-inline-maxlength", field.MaxLength.ToString(CultureInfo.InvariantCulture)),
                new("data-inline-multiline", field.IsMultiline ? "true" : "false"),
            ]
            : [];
}
