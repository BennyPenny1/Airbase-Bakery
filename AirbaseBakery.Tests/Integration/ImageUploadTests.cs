using System.Net;
using AirbaseBakery.Core.Images;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Tests.TestSupport;

namespace AirbaseBakery.Tests;

[Category("Images")]
public class ImageUploadTests
{
    [Category("Integration")]
    [TestCase("/Owner/ProductEdit", "Input.NewMedia", "?handler=Upload")]
    [TestCase("/CustomRequest", "Input.Photos", "")]
    public async Task PhotoFormsDisplayAndEnforceTheConfiguredLimit(string path, string field, string handler)
    {
        using var factory = new StoreFactory(new Dictionary<string, string?> { ["Images:MaxPhotoBytes"] = "32", });
        HttpClient client = factory.CreateBrowser();
        if (path.StartsWith("/Owner", StringComparison.Ordinal))
        {
            await client.SignInAsOwnerAsync();
        }
        else
        {
            await client.RegisterAsync("customer@example.com");
        }

        (await client.GetStringAsync(path)).Should().Contain("32 bytes");

        using HttpResponseMessage response = await client.PostMultipartAsync(
            path,
            new Dictionary<string, string>
            {
                ["Input.Name"] = "Customer", ["Input.Email"] = "customer@example.com",
                ["Input.Description"] = "Cinnamon rolls"
            },
            (field, await TestIcons.PngAsync(), "roll.png"),
            path + handler);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).Should().Contain("Choose an image no larger than 32 bytes.");
    }

    [Category("Integration")]
    [Test]
    public async Task HiddenProductImagesAreOnlyServedToTheOwner()
    {
        using var factory = new StoreFactory();
        byte[] png = await TestIcons.PngAsync();
        string name = string.Empty;
        await factory.WithDbAsync(async db =>
        {
            name = await Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions
                .GetRequiredService<ImageUploads>(factory.Services)
                .SaveAsync(new MemoryStream(png), png.Length);
            db.Products.Add(new Product { Name = "Hidden", PriceCents = 100, IsAvailable = false, ImagePath = name, });
            await db.SaveChangesAsync();
        });
        (await factory.CreateBrowser().GetAsync("/media/" + name)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await factory.CreateBrowser().GetAsync("/media/not-a-name.png")).StatusCode.Should()
            .Be(HttpStatusCode.NotFound);
        HttpClient owner = factory.CreateBrowser();
        await owner.SignInAsOwnerAsync();
        HttpResponseMessage response = await owner.GetAsync("/media/" + name);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("image/webp");
    }
}