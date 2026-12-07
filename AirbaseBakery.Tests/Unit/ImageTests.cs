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