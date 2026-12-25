using AirbaseBakery.Core.Images;
using AirbaseBakery.Core.Options;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Options;

namespace AirbaseBakery.Tests;

[Category("Images")]
[Category("Unit")]
public class ImageTests
{
    private string directory = string.Empty;
    private ImageUploads uploads = null!;

    [SetUp]
    public void SetUp()
    {
        directory = Path.Combine(Path.GetTempPath(), "airbase-images-" + Guid.NewGuid().ToString("N"));
        IOptions<ImageStorageOptions> options = Options.Create(new ImageStorageOptions { LocalDirectory = directory, });
        uploads = new ImageUploads(
            new LocalImageStore(options, new HostingEnvironment { ContentRootPath = directory, }),
            options);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, true);
        }
    }

    [Test]
    public async Task ValidImagesAreReencodedAndStoredUnderRandomNames()
    {
        byte[] png = await TestIcons.PngAsync();
        string name = await uploads.SaveAsync(new MemoryStream(png), png.Length);
        ImageUploads.IsValidName(name).Should().BeTrue();
        await using Stream? stored = await uploads.OpenAsync(name);
        stored.Should().NotBeNull();
        (await uploads.OpenAsync("../" + name)).Should().BeNull();
        (await uploads.OpenAsync(null)).Should().BeNull();
    }

    [Test]
    public async Task APhotoThatWasOnlyPartlySavedIsRefused()
    {
        byte[] png = await TestIcons.PngAsync(1200, 600);
        byte[] half = png[..(png.Length / 2)];

        await uploads.Invoking(u => u.SaveAsync(new MemoryStream(half), half.Length))
            .Should().ThrowAsync<InvalidDataException>().WithMessage("Part of that photo is missing*");
    }

    [Test]
    public async Task SmallerCopiesAreMadeOnceAndRemovedWithTheOriginal()
    {
        byte[] png = await TestIcons.PngAsync(1200, 600);
        string name = await uploads.SaveAsync(new MemoryStream(png), png.Length);

        (Stream Content, string ContentType) small = (await uploads.OpenVariantAsync(name, 480))!.Value;
        await using (small.Content)
        {
            small.ContentType.Should().Be("image/webp");
            using SkiaSharp.SKBitmap bitmap = SkiaSharp.SKBitmap.Decode(small.Content);
            (bitmap.Width, bitmap.Height).Should().Be((480, 240));
        }

        Directory.GetFiles(directory).Should().HaveCount(2, "the copy is kept for next time");
        (await uploads.OpenVariantAsync(name, 481)).Should().BeNull("only the listed widths exist");
        (await uploads.OpenVariantAsync("../" + name, 480)).Should().BeNull();

        await uploads.DeleteAsync(name);
        Directory.GetFiles(directory).Should().BeEmpty();
    }

    [Test]
    public async Task InvalidImageDataAndExcessivePixelDimensionsAreRejected()
    {
        byte[] text = "not an image"u8.ToArray();
        await FluentActions.Awaiting(() => uploads.SaveAsync(new MemoryStream(text), text.Length))
            .Should()
            .ThrowAsync<InvalidDataException>();
        byte[] huge = await TestIcons.PngAsync(ImageUploads.MaxDimension + 1, 1);
        await FluentActions.Awaiting(() => uploads.SaveAsync(new MemoryStream(huge), huge.Length))
            .Should()
            .ThrowAsync<InvalidDataException>()
            .WithMessage("*dimensions*");
        Directory.Exists(directory).Should().BeFalse("nothing is written for rejected uploads");
    }

    [Test]
    public async Task ConfiguredLimitAcceptsItsBoundaryAndRejectsLargerStreams()
    {
        byte[] png = await TestIcons.PngAsync();
        IOptions<ImageStorageOptions> options = Options.Create(
            new ImageStorageOptions
            {
                LocalDirectory = directory,
                MaxPhotoBytes = png.Length
            });
        var configured = new ImageUploads(
            new LocalImageStore(options, new HostingEnvironment { ContentRootPath = directory, }),
            options);

        string name = await configured.SaveAsync(new MemoryStream(png), png.Length);
        ImageUploads.IsValidName(name).Should().BeTrue();

        byte[] tooLarge = [.. png, 0,];
        await FluentActions.Awaiting(() => configured.SaveAsync(new MemoryStream(tooLarge), tooLarge.Length))
            .Should()
            .ThrowAsync<InvalidDataException>()
            .WithMessage($"*{configured.SizeLimit}*");
        await FluentActions.Awaiting(() => configured.SaveAsync(new MemoryStream(tooLarge), png.Length))
            .Should()
            .ThrowAsync<InvalidDataException>()
            .WithMessage($"*{configured.SizeLimit}*");
        Directory.GetFiles(directory).Should().ContainSingle();
    }
}