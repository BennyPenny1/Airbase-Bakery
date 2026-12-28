using System.Net;
using System.Text.RegularExpressions;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Tests;

/// <summary>
/// The "add, arrange, save" photo editors. Each test is one multi-step owner journey: the steps depend on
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
    public async Task APhotoFromAboveIsOnlyShownForItsOwnRoll()
    {
        using var factory = new StoreFactory();
        HttpClient client = await factory.CreateOwnerBrowserAsync();
        const string editor = "/Owner/ProductEdit";

        // Add first bake WITH a top-down photo
        byte[] png = await TestIcons.PngAsync();
        using (var first = new MultipartFormDataContent
               {
                   { new StringContent(await client.TokenAsync(editor)), "__RequestVerificationToken" },
                   { new StringContent("First roll"), "Input.Name" },
                   { new StringContent("5.00"), "Input.Price" },
                   { new StringContent("1"), "Input.MinimumQuantity" },
                   { new StringContent("false"), "Input.IsArchived" },
                   { new ByteArrayContent(png), "Input.NewMedia", "roll.png" },
                   { new ByteArrayContent(png), "Input.TopDownPhoto", "topdown.png" }
               })
        {
            (await client.PostAsync(editor, first)).StatusCode.Should().Be(HttpStatusCode.Redirect);
        }

        // Add second bake WITHOUT a top-down photo
        using (var second = new MultipartFormDataContent
               {
                   { new StringContent(await client.TokenAsync(editor)), "__RequestVerificationToken" },
                   { new StringContent("Second roll"), "Input.Name" },
                   { new StringContent("5.50"), "Input.Price" },
                   { new StringContent("1"), "Input.MinimumQuantity" },
                   { new StringContent("false"), "Input.IsArchived" },
                   { new ByteArrayContent(png), "Input.NewMedia", "roll.png" }
               })
        {
            (await client.PostAsync(editor, second)).StatusCode.Should().Be(HttpStatusCode.Redirect);
        }

        List<Product> products = await factory.QueryDbAsync(db => db.Products.OrderBy(p => p.Name).ToListAsync());
        products[0].TopDownImagePath.Should().NotBeNullOrWhiteSpace();
        products[1].TopDownImagePath.Should().BeNull();

        string topDownUrl = "/media/" + products[0].TopDownImagePath;
        (await factory.CreateBrowser().GetAsync(topDownUrl)).StatusCode.Should().Be(HttpStatusCode.OK);

        string homeHtml = await factory.CreateBrowser().GetStringAsync("/");
        homeHtml.Should().Contain(topDownUrl);
        Regex.Matches(homeHtml, Regex.Escape($"src=\"{topDownUrl}?w=")).Count.Should().Be(1,
            "another roll's photo would show the wrong flavor");

        // Remove the top-down photo from the first bake
        string editPath = $"{editor}/{products[0].Id}";
        using (var remove = new MultipartFormDataContent
               {
                   { new StringContent(await client.TokenAsync(editPath)), "__RequestVerificationToken" },
                   { new StringContent(products[0].Id.ToString()), "Input.Id" },
                   { new StringContent("First roll"), "Input.Name" },
                   { new StringContent("5.00"), "Input.Price" },
                   { new StringContent("1"), "Input.MinimumQuantity" },
                   { new StringContent("false"), "Input.IsArchived" },
                   { new StringContent("true"), "Input.RemoveTopDownPhoto" }
               })
        {
            (await client.PostAsync(editPath, remove)).StatusCode.Should().Be(HttpStatusCode.Redirect);
        }

        (await factory.QueryDbAsync(db => db.Products.SingleAsync(p => p.Id == products[0].Id))).TopDownImagePath.Should().BeNull();
        (await client.GetAsync(topDownUrl)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Test]
    public async Task OwnerArrangesAndRemovesProductPhotosBeforeSaving()
    {
        using var factory = new StoreFactory();
        HttpClient client = await factory.CreateOwnerBrowserAsync();
        const string editor = "/Owner/ProductEdit";

        // The upload with the rest of the form still empty: no validation complaints, two pending tiles.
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
                ("Input.IsArchived", "false"), ("Input.MediaOrder", pending[1]), ("Input.MediaOrder", pending[0])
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
                ("Input.MinimumQuantity", "1"), ("Input.IsArchived", "false"), ("Input.MediaOrder", pending[1]),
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
        action.Success.Should().BeTrue("adding photos must submit to the upload handler");
        return WebUtility.HtmlDecode(action.Groups[1].Value);
    }

    private static string SaveAction(string html)
    {
        Match action = Regex.Match(
            html,
            """<form\b(?=[^>]*enctype="multipart/form-data")[^>]*\baction="([^"]+)"[^>]*>""");
        action.Success.Should().BeTrue("the editor must specify where to save after adding photos");
        return WebUtility.HtmlDecode(action.Groups[1].Value);
    }

    [GeneratedRegex(@"name=""Input\.MediaOrder"" value=""([a-f0-9]{32}\.(?:png|webp))""")]
    private static partial Regex PendingPhoto();
}
