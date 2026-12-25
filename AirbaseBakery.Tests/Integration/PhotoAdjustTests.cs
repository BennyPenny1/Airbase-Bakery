using System.Net;
using System.Net.Http.Json;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;
using SkiaSharp;

namespace AirbaseBakery.Tests.Integration;

[Category("Integration")]
public class PhotoAdjustTests
{
    private const string Content = "/Owner/SiteContent";

    private sealed record Adjusted(string Photo);

    [Test]
    public async Task ASavedPhotoCanBeFramedAgainFromTheFullPhoto()
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        string first = await UploadHeroAsync(factory, owner);
        (await WidthAsync(owner, $"/media/{first}")).Should().Be(40);
        (await WidthAsync(owner, $"/owner/photos/{first}/full")).Should().Be(200);

        HttpResponseMessage response = await AdjustAsync(owner, first, "hero", 60);

        string second = (await response.Content.ReadFromJsonAsync<Adjusted>())!.Photo;
        (await factory.QueryDbAsync(db => db.SiteCopy.SingleAsync())).HeroPhotoPath.Should().Be(second).And.NotBe(first);
        (await WidthAsync(factory.CreateBrowser(), $"/media/{second}")).Should().Be(60);
        (await WidthAsync(owner, $"/owner/photos/{second}/full")).Should().Be(200, "it can be framed again and again");
        Directory.GetFiles(factory.ImageDirectory).Select(Path.GetFileName).Should().OnlyContain(f => !f!.StartsWith(first.Substring(0, 32)));
    }

    [Test]
    public async Task AdjustingOnePlaceLeavesTheSamePhotoElsewhereAlone()
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        string photo = await UploadHeroAsync(factory, owner);
        await factory.WithDbAsync(async db =>
        {
            db.Products.Add(new Product { Name = "Classic", PriceCents = 400, ImagePath = photo, Images = [new ProductImage { ImagePath = photo }] });
            await db.SaveChangesAsync();
        });

        (await AdjustAsync(owner, photo, "bake", 60)).StatusCode.Should().Be(HttpStatusCode.OK);

        Product bake = await factory.QueryDbAsync(db => db.Products.Include(p => p.Images).SingleAsync());
        bake.ImagePath.Should().NotBe(photo).And.Be(bake.Images.Single().ImagePath);
        (await factory.QueryDbAsync(db => db.SiteCopy.SingleAsync())).HeroPhotoPath.Should().Be(photo);
        (await WidthAsync(owner, $"/media/{photo}")).Should().Be(40);
    }

    [Test]
    public async Task OnlyTheOwnerCanSeeOrReplaceFullPhotos()
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        string photo = await UploadHeroAsync(factory, owner);
        HttpClient customer = factory.CreateBrowser();
        await customer.RegisterAsync("customer@example.com", fullName: "Cam Customer");

        (await customer.GetAsync($"/owner/photos/{photo}/full")).StatusCode.Should().NotBe(HttpStatusCode.OK);
        (await customer.GetAsync($"/media/{photo.Replace(".webp", "-full.webp")}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await AdjustAsync(customer, photo, "hero", 60, "/Contact")).StatusCode.Should().NotBe(HttpStatusCode.OK);
        (await factory.QueryDbAsync(db => db.SiteCopy.SingleAsync())).HeroPhotoPath.Should().Be(photo);
    }

    [TestCase("about")]
    [TestCase("nowhere")]
    public async Task AdjustingAPhotoThatIsNotInThatPlaceKeepsNothing(string place)
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        string photo = await UploadHeroAsync(factory, owner);
        int files = Directory.GetFiles(factory.ImageDirectory).Length;

        (await AdjustAsync(owner, photo, place, 60)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        Directory.GetFiles(factory.ImageDirectory).Should().HaveCount(files);
    }

    private static async Task<string> UploadHeroAsync(StoreFactory factory, HttpClient owner)
    {
        using var form = new MultipartFormDataContent
        {
            { new StringContent(await owner.TokenAsync(Content)), "__RequestVerificationToken" },
            { new ByteArrayContent(await TestIcons.PngAsync(40, 50)), "Photos.HeroUpload", "hero.png" },
            { new ByteArrayContent(await TestIcons.PngAsync(200, 100)), "Photos.HeroUpload.Full", "hero.png" }
        };
        (await owner.PostAsync(Content + "?handler=Photos", form)).StatusCode.Should().Be(HttpStatusCode.Redirect);
        return (await factory.QueryDbAsync(db => db.SiteCopy.SingleAsync())).HeroPhotoPath!;
    }

    private static async Task<HttpResponseMessage> AdjustAsync(HttpClient client, string photo, string place, int width, string tokenPage = Content)
    {
        using var form = new MultipartFormDataContent
        {
            { new StringContent(await client.TokenAsync(tokenPage)), "__RequestVerificationToken" },
            { new StringContent(photo), "photo" },
            { new StringContent(place), "place" },
            { new ByteArrayContent(await TestIcons.PngAsync(width, 50)), "file", "photo.png" }
        };
        return await client.PostAsync("/owner/photos/adjust", form);
    }

    private static async Task<int> WidthAsync(HttpClient client, string address)
    {
        using SKBitmap picture = SKBitmap.Decode(await client.GetByteArrayAsync(address));
        return picture.Width;
    }
}
