using System.Net;
using AirbaseBakery.Core.Email;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;

namespace AirbaseBakery.Tests.Unit;

public class OwnerEmailTests
{
    private static readonly EmailLook Look = new(null, SitePalette.Default, "Tagline");
    private static readonly PickupPlace Place = new("9:00 AM – 11:00 AM", "The gate");

    private static Order Sample() => new()
    {
        Id = 12, PickupDate = new DateOnly(2030, 4, 4), CustomerNotes = "No <b>nuts</b>",
        Items = [new OrderItem { ProductName = "Roll", UnitPriceCents = 425, Quantity = 2 }]
    };

    [Test]
    public void APaidOrderHasTheDesignPlainTextAndAButtonToTheOrder()
    {
        OwnerNews news = OwnerEmails.Paid(Sample(), "Kim <Lee>");
        const string url = "https://shop.example/Owner/Orders?tab=all&q=12";

        EmailMessage mail = OwnerEmails.Write(news, "owner@example.com", url, Look);

        news.Path.Should().Be("/Owner/Orders?tab=all&q=12");
        mail.Html.Should().Contain("Kim &lt;Lee&gt; has paid.").And.Contain("No &lt;b&gt;nuts&lt;/b&gt;").And.NotContain("<b>nuts").And
            .Contain($"href=\"{WebUtility.HtmlEncode(url)}\"").And.Contain("$8.50").And.NotContain(">https://");
        mail.PlainText.Should().Contain("No <b>nuts</b>").And.Contain("2 x Roll").And.Contain("April 4, 2030").And.Contain(url);
    }

    [Test]
    public void WithoutAPublicAddressThereIsNoButton() =>
        OwnerEmails.Write(new OwnerNews("Subject", "Message", "/Owner/Orders", "Open"), "o@example.com", null, Look).Html.Should().NotContain("<a ");

    [TestCase("Jordan Park", "I set this aside.", "Hi Jordan,<br/>I set this aside.")]
    [TestCase("Mrs. Park", "I set this aside.", "Hi Mrs. Park,<br/>I set this aside.")]
    [TestCase("Jordan Park", "Hello my friend! I set this aside.", ">Hello my friend!")]
    [TestCase("Jordan Park", "History is full of rolls.", "Hi Jordan,<br/>History")]
    public void CustomersAreGreetedOnceByTheirFirstName(string name, string words, string expected)
    {
        var request = new CustomRequest { Name = name, Email = "a@example.com", MadeByOwner = true, EmailBody = words };

        CustomerEmails.CustomOrderApproved(request, Sample(), "https://shop.example/pay", Place, Look).Html.Should().Contain(expected);
    }

    [Test]
    public void ARefundOfLessThanWasPaidShowsBoth()
    {
        EmailMessage mail = CustomerEmails.Refunded(Sample(), 500, "a@example.com", null, Look);

        mail.Html.Should().Contain("Total paid").And.Contain("$8.50").And.Contain("Refunded").And.Contain("$5.00").And.NotContain("Hi ");
    }

    [Test]
    public void AccountEmailsAlsoWriteTheAddressOut()
    {
        const string url = "https://shop.example/Identity/Account/ResetPassword?code=abc&email=a%40example.com";
        foreach (string body in new[] { CustomerEmails.PasswordResetBody(url), CustomerEmails.EmailChangeBody(url), CustomerEmails.BackOnListBody(url) })
        {
            EmailMessage mail = CustomerEmails.Account("a@example.com", "Subject", body, Look);

            mail.Html.Should().Contain($"Button not working? Paste this into your browser:<br/><span style=\"word-break:break-all;\">{WebUtility.HtmlEncode(url)}</span>");
            mail.PlainText.Should().Contain($"Button not working? Paste this into your browser:\n{url}");
        }
    }

    private static EmailMessage Asked(string type, string description, params (int Quantity, Product Bake)[] bakes) => OwnerEmails.Write(
        OwnerEmails.Asked(
            new CustomRequest
            {
                Name = "Kim Lee", Email = "kim@example.com", RequestType = type, Description = description, ApproximateDate = new DateOnly(2030, 4, 4),
                RequestedItems = bakes.Select(b => new CustomRequestItem { Quantity = b.Quantity, Product = b.Bake }).ToList()
            },
            "private pickup request"),
        "owner@example.com", "https://shop.example/Owner/CustomRequests", Look);

    private static readonly Product Roll = new() { Name = "Roll", PriceCents = 400, RollingPriceStartQuantity = 4, RollingAdditionalPriceCents = 300 };
    private static readonly Product Bun = new() { Name = "Bun", PriceCents = 250 };

    [TestCase("Requested bakes:\n- 6 x Roll\n- 2 x Bun\n\nNotes:\nNo nuts please")]
    [TestCase("Requested flavors:\n- 6 x Roll\n- 2 x Bun\n\nNotes:\nNo nuts please")]
    public void ARequestShowsItsBakesWithATotalAndOnlyTheirOwnWords(string description)
    {
        EmailMessage mail = Asked(CustomRequestTypes.CustomDate, description, (6, Roll), (2, Bun));

        // Six rolls: four at $4 and two at $3.
        mail.Html.Should().Contain("6 &#215; Roll").And.Contain("$22.00").And.Contain("$5.00").And.Contain("Total at menu prices").And.Contain("$27.00").And
            .Contain("Thursday,").And.Contain("No nuts please").And.NotContain("Requested bakes").And.NotContain("Requested flavors").And.NotContain("Notes:");
        mail.PlainText.Should().Contain("- 6 x Roll: $22.00\n- 2 x Bun: $5.00\nTotal at menu prices: $27.00").And.Contain("Kim Lee:\nNo nuts please");
    }

    [TestCase(CustomRequestTypes.CustomDate, "Requested flavors:\n- 2 x Bun\n- 4 x custom bake (see notes)\n\nNotes:\nA wreath", "4 x custom bake: No price yet")]
    [TestCase(CustomRequestTypes.CustomBake, "Requested bakes:\n- 2 x Bun\n\nNotes:\nA wreath", "Custom bake: No price yet")]
    public void ACustomBakeHasNoPriceSoTheTotalSaysItIsWithoutIt(string type, string description, string line)
    {
        EmailMessage mail = Asked(type, description, (2, Bun));

        mail.PlainText.Should().Contain($"- 2 x Bun: $5.00\n- {line}\nMenu bakes only: $5.00").And.Contain("Kim Lee:\nA wreath");
        mail.Html.Should().NotContain("Total at menu prices");
    }

    [Test]
    public void ARequestWithNothingPickedIsOnlyTheirWordsAndOneWithoutWordsHasNoQuote()
    {
        Asked(CustomRequestTypes.CustomDate, "Something lemony").Html.Should().Contain("Something lemony").And.NotContain("Total").And.NotContain("Menu bakes only");

        string wordless = Asked(CustomRequestTypes.CustomDate, "Requested bakes:\n- 2 x Bun", (2, Bun)).PlainText;
        wordless.Should().Contain("Total at menu prices: $5.00").And.NotContain("Kim Lee:\n");
    }
}
