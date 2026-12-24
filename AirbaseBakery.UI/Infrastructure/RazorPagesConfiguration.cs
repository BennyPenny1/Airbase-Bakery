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
    public void Configure(RazorPagesOptions pages)
    {
        pages.Conventions.AuthorizeFolder("/Owner", Policies.Owner);
        AddPhotoLimits(pages, "/Owner/Gallery", GalleryModel.MaxSlides);
        AddPhotoLimits(pages, "/Owner/ProductEdit", ProductEditModel.MaxPhotos);
        AddPhotoLimits(pages, "/Owner/PickupDateWizard", 2);
        AddPhotoLimits(pages, "/Owner/Emails", 2);
        AddPhotoLimits(pages, "/Owner/Theme", 4);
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