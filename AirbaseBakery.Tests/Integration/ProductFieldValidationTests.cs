using System.Net;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Tests;

[Category("Integration")]
public class ProductFieldValidationTests
{
    [Test]
    public async Task FieldValidationRequiresTokenAndDoesNotSave()
    {
        using var factory = new StoreFactory();
        HttpClient client = factory.CreateBrowser();
        await client.SignInAsOwnerAsync();
        const string page = "/Owner/ProductEdit";
        const string endpoint = "/Owner/ProductEdit?handler=ValidateField";
        var fields = new Dictionary<string, string> { ["Input.Name"] = string.Empty, };

        void Trigger(string name)
        {
            client.DefaultRequestHeaders.Remove("HX-Trigger-Name");
            client.DefaultRequestHeaders.Add("HX-Trigger-Name", name);
        }

        Trigger("Input.Name");
        (await client.PostAsync(endpoint, new FormUrlEncodedContent(fields))).StatusCode.Should()
            .Be(HttpStatusCode.BadRequest);
        HttpResponseMessage invalid = await client.PostFormAsync(page, fields, endpoint);
        invalid.StatusCode.Should().Be(HttpStatusCode.OK);
        (await invalid.Content.ReadAsStringAsync()).Should().Contain("Give your bake a name.");
        fields["Input.Name"] = "A roll";
        (await (await client.PostFormAsync(page, fields, endpoint)).Content.ReadAsStringAsync()).Should().BeEmpty();
        Trigger("Input.Price");
        fields["Input.Price"] = "not-a-number";
        (await (await client.PostFormAsync(page, fields, endpoint)).Content.ReadAsStringAsync()).Should().NotBeEmpty();
        Trigger("Input.Id");
        (await client.PostFormAsync(page, fields, endpoint)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await factory.QueryDbAsync(db => db.Products.CountAsync())).Should().Be(0);
    }
}