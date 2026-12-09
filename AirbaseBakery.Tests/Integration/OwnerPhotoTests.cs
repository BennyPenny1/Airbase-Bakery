using System.Net;
using System.Text.RegularExpressions;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Tests;

/// <summary>
/// The "Add files, arrange, save" photo editors. Each test is one multi-step owner journey: the steps depend on
/// each other because uploaded photos are only pending until the form is saved.
/// </summary>
[Category("Integration")]
[Category("Owner")]
[Category("Images")]
public partial class OwnerPhotoTests
{
    private static async Task<HttpResponseMessage> PostEditorAsync(
        HttpClient client,
        string tokenPage,
        string path,
        IEnumerable<(string Key, string Value)> fields,
        int files)
    {
        byte[] png = await TestIcons.PngAsync();
        var content = new MultipartFormDataContent
            { { new StringContent(await client.TokenAsync(tokenPage)), "__RequestVerificationToken" }, };
        foreach ((string key, string value) in fields)
        {
            content.Add(new StringContent(value), key);
        }

        for (int i = 0; i < files; i++)
        {
            content.Add(new ByteArrayContent(png), "Input.NewMedia", $"photo{i}.png");
        }

        return await client.PostAsync(path, content);
    }

    private static string[] PendingPhotoNames(string html) =>
        PendingPhoto().Matches(html).Select(m => m.Groups[1].Value).ToArray();

    [Test]
    public async Task OwnerManagesTheAboutPageSlideshow()
    {
        using var factory = new StoreFactory();
        HttpClient client = await factory.CreateOwnerBrowserAsync();
        const string gallery = "/Owner/Gallery";

        // "Add files": two New tiles, nothing on the About page yet.
        using HttpResponseMessage uploaded = await PostEditorAsync(
            client,
            gallery,
            UploadAction(await client.GetStringAsync(gallery)),
            [],
            2);
        uploaded.StatusCode.Should().Be(HttpStatusCode.OK);
        string html = await uploaded.Content.ReadAsStringAsync();
        string[] pending = PendingPhotoNames(html);
        pending.Should().HaveCount(2);
        (await factory.CreateBrowser().GetStringAsync("/About")).Should().NotContain("Fresh bakes gallery");

        // Save in swapped order with descriptions; a blank description falls back to the default.
        using HttpResponseMessage saved = await PostEditorAsync(
            client,
            gallery,
            SaveAction(html),
            [
                ("Input.MediaOrder", pending[1]), ("Input.MediaOrder", pending[0]),
                ("Input.Details[0].Key", pending[1]), ("Input.Details[0].Value.AltText", "Second tray"),
                ("Input.Details[0].Value.Caption", "Second tray caption"),
                ("Input.Details[1].Key", pending[0]), ("Input.Details[1].Value.AltText", string.Empty)
            ],
            0);
        saved.Location().Should().Be(gallery);
        string about = await factory.CreateBrowser().GetStringAsync("/About");
        about.Should()
            .Contain("Fresh bakes gallery")
            .And.Contain("alt=\"Second tray\"")
            .And.Contain("Pause slideshow")
            .And.Contain($"alt=\"{UI.Pages.Owner.GalleryModel.DefaultAltText}\"");
        about.IndexOf("Second tray", StringComparison.Ordinal)
            .Should()
            .BeLessThan(about.IndexOf(UI.Pages.Owner.GalleryModel.DefaultAltText, StringComparison.Ordinal));

        // Tick Remove on the second one and save: gone from the slideshow and from storage.
        List<GalleryImage> slides =
            await factory.QueryDbAsync(db => db.GalleryImages.OrderBy(g => g.SortOrder).ToListAsync());
        (await factory.CreateBrowser().GetAsync("/media/" + slides[1].ImagePath)).StatusCode.Should()
            .Be(HttpStatusCode.OK);
        using HttpResponseMessage removed = await PostEditorAsync(
            client,
            gallery,
            gallery,
            [
                ("Input.MediaOrder", slides[0].Id.ToString()), ("Input.MediaOrder", slides[1].Id.ToString()),
                ("Input.RemoveMedia", slides[1].Id.ToString())
            ],
            0);
        removed.Location().Should().Be(gallery);
        (await factory.QueryDbAsync(db => db.GalleryImages.CountAsync())).Should().Be(1);
        (await factory.CreateBrowser().GetAsync("/media/" + slides[1].ImagePath)).StatusCode.Should()
            .Be(HttpStatusCode.NotFound);
        (await factory.QueryDbAsync(db => db.GalleryImages.SingleAsync())).AltText.Should()
            .Be("Second tray", "saving without details keeps the existing description");
    }

    [Test]
    public async Task OwnerArrangesAndRemovesProductPhotosBeforeSaving()
    {
        using var factory = new StoreFactory();
        HttpClient client = await factory.CreateOwnerBrowserAsync();
        const string editor = "/Owner/ProductEdit";

        // "Add files" with the rest of the form still empty: no validation complaints, two pending tiles.
        using HttpResponseMessage uploaded = await PostEditorAsync(
            client,
            editor,
            UploadAction(await client.GetStringAsync(editor)),
            [],
            2);
        uploaded.StatusCode.Should().Be(HttpStatusCode.OK);
        string html = await uploaded.Content.ReadAsStringAsync();
        html.Should().NotContain(">Give your bake a name.<", "nothing but the files is checked");
        string[] pending = PendingPhotoNames(html);
        pending.Should().HaveCount(2);
        (await client.GetAsync("/media/" + pending[0])).StatusCode.Should()
            .Be(HttpStatusCode.OK, "the owner can preview it");

        // Save with the order swapped.
        using HttpResponseMessage saved = await PostEditorAsync(
            client,
            editor,
            SaveAction(html),
            [
                ("Input.Name", "Arranged roll"), ("Input.Price", "4"), ("Input.MinimumQuantity", "1"),
                ("Input.IsAvailable", "true"), ("Input.MediaOrder", pending[1]), ("Input.MediaOrder", pending[0])
            ],
            0);
        saved.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Product product = await factory.QueryDbAsync(db => db.Products.Include(p => p.Images).SingleAsync());
        product.Images.OrderBy(i => i.SortOrder).Select(i => i.ImagePath).Should().Equal(pending[1], pending[0]);
        product.ImagePath.Should().Be(pending[1], "the first photo is the cover");

        // Add one more, tick Remove on it, save: it's gone from the bake and from storage.
        string editPath = $"{editor}/{product.Id}";
        using HttpResponseMessage again = await PostEditorAsync(
            client,
            editor,
            UploadAction(await client.GetStringAsync(editPath)),
            [("Input.Id", product.Id.ToString()),],
            1);
        string extra = PendingPhotoNames(await again.Content.ReadAsStringAsync()).Except(pending).Single();
        using HttpResponseMessage removed = await PostEditorAsync(
            client,
            editor,
            editPath,
            [
                ("Input.Id", product.Id.ToString()), ("Input.Name", "Arranged roll"), ("Input.Price", "4"),
                ("Input.MinimumQuantity", "1"), ("Input.IsAvailable", "true"), ("Input.MediaOrder", pending[1]),
                ("Input.MediaOrder", pending[0]), ("Input.MediaOrder", extra), ("Input.RemoveMedia", extra)
            ],
            0);
        removed.StatusCode.Should().Be(HttpStatusCode.Redirect);
        product = await factory.QueryDbAsync(db => db.Products.Include(p => p.Images).SingleAsync());
        product.Images.Select(i => i.ImagePath).Should().NotContain(extra);
        (await client.GetAsync("/media/" + extra)).StatusCode.Should()
            .Be(HttpStatusCode.NotFound, "the file was deleted");
        (await client.GetStringAsync(editPath)).Should().NotContain(extra);
    }

    private static string UploadAction(string html)
    {
        Match action = Regex.Match(html, """<button\b(?=[^>]*data-upload-button)[^>]*\bformaction="([^"]+)"[^>]*>""");
        action.Success.Should().BeTrue("Add files must submit to the upload handler");
        return WebUtility.HtmlDecode(action.Groups[1].Value);
    }

    private static string SaveAction(string html)
    {
        Match action = Regex.Match(
            html,
            """<form\b(?=[^>]*enctype="multipart/form-data")[^>]*\baction="([^"]+)"[^>]*>""");
        action.Success.Should().BeTrue("the editor must specify where to save after Add files");
        return WebUtility.HtmlDecode(action.Groups[1].Value);
    }

    [GeneratedRegex(@"name=""Input\.MediaOrder"" value=""([a-f0-9]{32}\.(?:png|webp))""")]
    private static partial Regex PendingPhoto();
}
