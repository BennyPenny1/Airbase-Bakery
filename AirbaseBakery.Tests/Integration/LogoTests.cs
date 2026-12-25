using AirbaseBakery.Core.Models;
using System.Net;
using System.Net.Http.Headers;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;
using SkiaSharp;

namespace AirbaseBakery.Tests;

[Category("Integration")]
public class LogoTests
{
    private const string ThemePage = "/Owner/Theme";

    [Test]
    public async Task EveryLogoOnTheSiteFollowsTheOwnersPictures()
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        await SaveAsync(owner, ("LogoFile", SKColors.Red), ("WideLogoFile", SKColors.Lime), ("FaviconFile", SKColors.Blue));
        SiteTheme theme = await factory.QueryDbAsync(db => db.SiteThemes.SingleAsync());
        HttpClient visitor = factory.CreateBrowser();

        string home = await visitor.GetStringAsync("/");
        home.Should().Contain($"/media/{theme.LogoImagePath}").And.Contain($"/media/{theme.WideLogoImagePath}")
            .And.Contain($"/media/{theme.FaviconImagePath}").And.NotContain("#brand-wings").And.NotContain("#brand-mark");
        (await visitor.GetAsync($"/media/{theme.WideLogoImagePath}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await MiddleOfAsync(visitor, "/brand/logo.png")).Red.Should().BeGreaterThan(200, "emails and search results use the main logo");
        (await MiddleOfAsync(visitor, "/brand/app-192.png")).Blue.Should().BeGreaterThan(200, "phones use the small icon");
        (await visitor.GetStringAsync("/brand/sender.svg")).Should()
            .Contain("baseProfile=\"tiny-ps\"").And.Contain("<title>Airbase Bakery</title>").And.NotContain("<image", "the sender picture is always the small built-in roll");
    }

    [Test]
    public async Task WideSpotsAndPhonesUseTheMainLogoUntilTheyHaveTheirOwn()
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        await SaveAsync(owner, ("LogoFile", SKColors.Red));

        HttpClient visitor = factory.CreateBrowser();
        (await visitor.GetStringAsync("/")).Should().NotContain("#brand-wings");
        (await MiddleOfAsync(visitor, "/brand/app-192.png")).Red.Should().BeGreaterThan(200);
    }

    [Test]
    public async Task RemovingTheWideLogoBringsTheDrawingBackAndDeletesThePicture()
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        await SaveAsync(owner, ("WideLogoFile", SKColors.Lime));
        string picture = (await factory.QueryDbAsync(db => db.SiteThemes.SingleAsync())).WideLogoImagePath!;

        Dictionary<string, string> form = Colors();
        form["Input.RemoveWideLogo"] = "true";
        await owner.PostFormAsync(ThemePage, form, ThemePage + "?handler=Save");

        (await factory.QueryDbAsync(db => db.SiteThemes.SingleAsync())).WideLogoImagePath.Should().BeNull();
        (await factory.CreateBrowser().GetStringAsync("/")).Should().Contain("#brand-wings");
        (await owner.GetAsync($"/media/{picture}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    private static Dictionary<string, string> Colors() => new()
    {
        ["Input.PrimaryColor"] = "#1B2F4B", ["Input.SurfaceColor"] = "#FBF6EC", ["Input.AccentColor"] = "#A34E24"
    };

    private static async Task SaveAsync(HttpClient owner, params (string Field, SKColor Color)[] files)
    {
        using var form = new MultipartFormDataContent();
        foreach ((string name, string value) in Colors())
        {
            form.Add(new StringContent(value), name);
        }

        form.Add(new StringContent(await owner.TokenAsync(ThemePage)), "__RequestVerificationToken");
        foreach ((string field, SKColor color) in files)
        {
            using var bitmap = new SKBitmap(90, 30);
            bitmap.Erase(color);
            var picture = new ByteArrayContent(bitmap.Encode(SKEncodedImageFormat.Png, 100).ToArray());
            picture.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            form.Add(picture, "Input." + field, "logo.png");
        }

        using HttpResponseMessage response = await owner.PostAsync(ThemePage + "?handler=Save", form);
        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
    }

    private static async Task<SKColor> MiddleOfAsync(HttpClient visitor, string address)
    {
        using HttpResponseMessage response = await visitor.GetAsync(address);
        response.Content.Headers.ContentType!.MediaType.Should().Be("image/png");
        using SKBitmap picture = SKBitmap.Decode(await response.Content.ReadAsByteArrayAsync());
        return picture.GetPixel(picture.Width / 2, picture.Height / 2);
    }
}
