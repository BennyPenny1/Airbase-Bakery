using AirbaseBakery.Core.Options;
using AirbaseBakery.Core.Security;
using AirbaseBakery.UI.Pages;
using AirbaseBakery.UI.Pages.Owner;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>Owner-area authorization and per-page upload size limits.</summary>
internal sealed class RazorPagesConfiguration(IOptions<ImageStorageOptions> images)
    : IConfigureOptions<RazorPagesOptions>
{
    /// <summary>
    /// Pages the built-in account screens add that this site replaces or never uses. Some would switch two-step
    /// sign-in off without asking for the password, so they are removed instead of just left unlinked.
    /// </summary>
    private static readonly string[] UnusedAccountPages =
    [
        "/Account/ConfirmEmail",
        "/Account/ExternalLogin",
        "/Account/LoginWithRecoveryCode",
        "/Account/RegisterConfirmation",
        "/Account/ResendEmailConfirmation",
        "/Account/Manage/Disable2fa",
        "/Account/Manage/DownloadPersonalData",
        "/Account/Manage/EnableAuthenticator",
        "/Account/Manage/ExternalLogins",
        "/Account/Manage/GenerateRecoveryCodes",
        "/Account/Manage/ResetAuthenticator",
        "/Account/Manage/SetPassword",
        "/Account/Manage/ShowRecoveryCodes",
        "/Account/Manage/TwoFactorAuthentication"
    ];

    public void Configure(RazorPagesOptions pages)
    {
        foreach (string page in UnusedAccountPages)
        {
            pages.Conventions.AddAreaPageRouteModelConvention("Identity", page, model => model.Selectors.Clear());
        }

        pages.Conventions.AuthorizeFolder("/Owner", Policies.Owner);
        // Twice as many files where the full photo is sent along with the framed one.
        AddPhotoLimits(pages, "/Owner/ProductEdit", (ProductEditModel.MaxPhotos + 1) * 2);
        AddPhotoLimits(pages, "/Owner/PickupDateWizard", 2);
        AddPhotoLimits(pages, "/Owner/Emails", 2);
        AddPhotoLimits(pages, "/Owner/Theme", 4);
        AddPhotoLimits(pages, "/Owner/SiteContent", 8);
        AddPhotoLimits(pages, "/CustomRequest", CustomRequestModel.MaxPhotos);
    }

    private void AddPhotoLimits(RazorPagesOptions pages, string page, int count)
    {
        long requestLimit = count * images.Value.MaxPhotoBytes + 1_000_000;
        pages.Conventions.AddPageApplicationModelConvention(
            page,
            model =>
            {
                model.Filters.Add(new RequestSizeLimitAttribute(requestLimit));
                model.Filters.Add(new RequestFormLimitsAttribute { MultipartBodyLengthLimit = requestLimit, });
            });
    }
}