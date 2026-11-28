using System.Net;
using AirbaseBakery.Core.Images;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Options;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;

namespace AirbaseBakery.Tests;

public class ImageTests
{
    private string directory = "";
    private ImageUploads uploads = null!;

    [SetUp]
    public void SetUp()
    {
        directory = Path.Combine(Path.GetTempPath(), "airbase-images-" + Guid.NewGuid().ToString("N"));
        var options = Microsoft.Extensions.Options.Options.Create(new ImageStorageOptions { LocalDirectory = directory });
        uploads = new ImageUploads(new LocalImageStore(options, new HostingEnvironment { ContentRootPath = directory }));
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(directory)) Directory.Delete(directory, true);
    }

    [Test]
    public async Task ValidImagesAreReencodedAndStoredUnderRandomNames()
    {
        var png = await TestImages.PngAsync();
        var name = await uploads.SaveAsync(new MemoryStream(png), png.Length);
        ImageUploads.IsValidName(name).Should().BeTrue();
        await using var stored = await uploads.OpenAsync(name);
        stored.Should().NotBeNull();
        (await uploads.OpenAsync("../" + name)).Should().BeNull();
        (await uploads.OpenAsync(null)).Should().BeNull();
    }

    [Test]
    public async Task InvalidAndOversizedUploadsAreRejected()
    {
        var text = "not an image"u8.ToArray();
        await FluentActions.Awaiting(() => uploads.SaveAsync(new MemoryStream(text), text.Length)).Should().ThrowAsync<InvalidDataException>();
        await FluentActions.Awaiting(() => uploads.SaveAsync(new MemoryStream([]), ImageUploads.MaxBytes + 1)).Should().ThrowAsync<InvalidDataException>();
        var huge = await TestImages.PngAsync(ImageUploads.MaxDimension + 1, 1);
        await FluentActions.Awaiting(() => uploads.SaveAsync(new MemoryStream(huge), huge.Length)).Should().ThrowAsync<InvalidDataException>().WithMessage("*dimensions*");
        Directory.Exists(directory).Should().BeFalse("nothing is written for rejected uploads");
    }

    [Test]
    public async Task HiddenProductImagesAreOnlyServedToTheOwner()
    {
        using var factory = new StoreFactory();
        var png = await TestImages.PngAsync();
        string name = "";
        await factory.WithDbAsync(async db =>
        {
            name = await Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<ImageUploads>(factory.Services).SaveAsync(new MemoryStream(png), png.Length);
            db.Products.Add(new Product { Name = "Hidden", PriceCents = 100, IsAvailable = false, ImagePath = name });
            await db.SaveChangesAsync();
        });
        (await factory.CreateBrowser().GetAsync("/media/" + name)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await factory.CreateBrowser().GetAsync("/media/not-a-name.png")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        var owner = factory.CreateBrowser();
        await owner.SignInAsOwnerAsync();
        var response = await owner.GetAsync("/media/" + name);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("image/png");
    }
}
