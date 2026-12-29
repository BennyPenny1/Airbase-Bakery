using System.Net;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Tests;

[Category("Integration")]
[Category("Owner")]
public class OwnerCatalogTests
{
    private const string Bakes = "/Owner/Products";
    private const string Editor = "/Owner/ProductEdit";
    private const string Content = "/Owner/SiteContent";

    private static Dictionary<string, string> Bake() => new()
    {
        ["Input.Name"] = "Shared roll", ["Input.Price"] = "5.00", ["Input.MinimumQuantity"] = "1",
        ["Input.IsArchived"] = "false"
    };

    /// <summary>A bake with one photo, which is also the homepage's main photo.</summary>
    private static async Task<Product> AddBakeWithHomepagePhotoAsync(StoreFactory factory, HttpClient owner)
    {
        using HttpResponseMessage added = await owner.PostMultipartAsync(
            Editor, Bake(), ("Input.NewMedia", await TestIcons.PngAsync(), "roll.png"));
        added.Location().Should().Be(Bakes);
        Product bake = await factory.QueryDbAsync(db => db.Products.Include(p => p.Images).SingleAsync());

        using HttpResponseMessage picked = await owner.PostMultipartAsync(
            Content,
            new Dictionary<string, string> { ["Photos.HeroPick"] = bake.ImagePath! },
            null,
            Content + "?handler=Photos");
        picked.StatusCode.Should().Be(HttpStatusCode.Redirect);
        return bake;
    }

    private static async Task<HttpStatusCode> PhotoStatusAsync(StoreFactory factory, string path) =>
        (await factory.CreateBrowser().GetAsync("/media/" + path)).StatusCode;

    [Test]
    public async Task EachPersonOnTheAboutPageHasTheirOwnPhoto()
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        HttpClient visitor = factory.CreateBrowser();
        (await visitor.GetStringAsync("/About")).Should().NotContain("about-person-photo");

        await owner.PostMultipartAsync(Content, new Dictionary<string, string>(), ("Photos.Owner2Upload", await TestIcons.PngAsync(), "jason.png"), Content + "?handler=Photos");

        SiteCopy copy = await factory.QueryDbAsync(db => db.SiteCopy.AsNoTracking().SingleAsync());
        copy.Owner1PhotoPath.Should().BeNull();
        (await visitor.GetStringAsync("/About")).Should().Contain(copy.Owner2PhotoPath);
        (await PhotoStatusAsync(factory, copy.Owner2PhotoPath!)).Should().Be(HttpStatusCode.OK);

        await owner.PostMultipartAsync(Content, new Dictionary<string, string> { ["Photos.RemoveOwner2"] = "true" }, null, Content + "?handler=Photos");
        Directory.GetFiles(factory.ImageDirectory).Should().BeEmpty();
    }

    [Test]
    public async Task DeletingABakeKeepsItsPhotoWhileTheHomepageUsesIt()
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        Product bake = await AddBakeWithHomepagePhotoAsync(factory, owner);

        await owner.PostEmptyFormAsync(Bakes, $"{Bakes}?handler=Delete&id={bake.Id}");

        (await factory.QueryDbAsync(db => db.Products.CountAsync())).Should().Be(0);
        (await PhotoStatusAsync(factory, bake.ImagePath!)).Should().Be(HttpStatusCode.OK);

        await owner.PostMultipartAsync(
            Content,
            new Dictionary<string, string> { ["Photos.RemoveHero"] = "true" },
            null,
            Content + "?handler=Photos");

        Directory.GetFiles(factory.ImageDirectory).Should().BeEmpty("nothing uses the photo any more");
    }

    [Test]
    public async Task RemovingAPhotoFromABakeKeepsItWhileTheHomepageUsesIt()
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        Product bake = await AddBakeWithHomepagePhotoAsync(factory, owner);
        Dictionary<string, string> fields = Bake();
        fields["Input.Id"] = bake.Id.ToString();
        fields["Input.RemoveMedia"] = bake.Images.Single().Id.ToString();

        using HttpResponseMessage saved = await owner.PostFormAsync($"{Editor}/{bake.Id}", fields);

        saved.Location().Should().Be(Bakes);
        (await factory.QueryDbAsync(db => db.ProductImages.CountAsync())).Should().Be(0);
        (await PhotoStatusAsync(factory, bake.ImagePath!)).Should().Be(HttpStatusCode.OK);
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task TheCircleFollowsANewMainPhotoUnlessItHasItsOwn(bool framedFromMain)
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        byte[] png = await TestIcons.PngAsync();
        Dictionary<string, string> fields = Bake();
        await owner.PostMultipartAsync(Editor, fields, ("Input.NewMedia", png, "main.png"));
        int id = await factory.QueryDbAsync(db => db.Products.Select(p => p.Id).SingleAsync());
        fields["Input.Id"] = id.ToString();
        fields["Input.TopDownIsMainPhoto"] = framedFromMain ? "true" : "false";
        await owner.PostMultipartAsync($"{Editor}/{id}", fields, ("Input.TopDownPhoto", png, "circle.png"));
        Product before = await factory.QueryDbAsync(db => db.Products.Include(p => p.Images).SingleAsync());
        before.TopDownImagePath.Should().NotBeNull();
        fields = Bake();
        fields["Input.Id"] = before.Id.ToString();

        await owner.PostFormAsync($"{Editor}/{before.Id}", new Dictionary<string, string>(fields));
        (await factory.QueryDbAsync(db => db.Products.SingleAsync())).TopDownImagePath.Should().Be(before.TopDownImagePath, "the main photo is the same");

        fields["Input.RemoveMedia"] = before.Images.Single().Id.ToString();
        using HttpResponseMessage saved = await owner.PostMultipartAsync($"{Editor}/{before.Id}", fields, ("Input.NewMedia", png, "other.png"));
        saved.Location().Should().Be(Bakes);

        Product after = await factory.QueryDbAsync(db => db.Products.SingleAsync());
        after.ImagePath.Should().NotBeNull().And.NotBe(before.ImagePath);
        after.TopDownImagePath.Should().Be(framedFromMain ? null : before.TopDownImagePath);
    }

    [Test]
    public async Task SavingABakeKeepsItsUnchangedPhotoFromAbove()
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        await owner.PostMultipartAsync(
            Editor, Bake(), ("Input.TopDownPhoto", await TestIcons.PngAsync(), "above.png"));
        Product bake = await factory.QueryDbAsync(db => db.Products.SingleAsync());
        Dictionary<string, string> fields = Bake();
        fields["Input.Id"] = bake.Id.ToString();
        fields["Input.Price"] = "6.00";

        await owner.PostFormAsync($"{Editor}/{bake.Id}", fields);

        Product saved = await factory.QueryDbAsync(db => db.Products.SingleAsync());
        saved.PriceCents.Should().Be(600);
        saved.TopDownImagePath.Should().Be(bake.TopDownImagePath);
        (await owner.GetAsync("/media/" + bake.TopDownImagePath)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Test]
    public async Task FieldErrorsAreShownWholeNextToTheirField()
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        // The page shell around the form only takes "#page-shell" out of a response, which would drop the message.
        (await owner.GetStringAsync(Editor)).Should().Contain("hx-select=\"unset\" hx-swap=\"innerHTML\"");
    }

    [Test]
    public async Task ContentPageGoesByOneName()
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        (await owner.GetStringAsync(Content)).Should()
            .Contain("Content &amp; photos</h1>")
            .And.Contain("Save wording")
            .And.NotContain("Site content");
    }
}
