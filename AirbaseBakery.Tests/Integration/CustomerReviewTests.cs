using System.Net;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.Tests.TestSupport;
using AwesomeAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AirbaseBakery.Tests.Integration;

/// <summary>Customers write a review once they have their bakes, and the owner decides whether it goes on the site.</summary>
public class CustomerReviewTests
{
    private const string Content = "/Owner/SiteContent";
    private const string Words = "Best <rolls> on base";
    private FakeEmail email = null!;
    private StoreFactory factory = null!;

    [SetUp]
    public void SetUp() => factory = new StoreFactory(new Dictionary<string, string?> { ["Email:Owner"] = "owner@example.com" }, emailDelivery: email = new FakeEmail());

    [TearDown]
    public void TearDown() => factory.Dispose();

    [Test]
    public async Task AReviewShowsOnlyOnceTheOwnerApprovesIt()
    {
        HttpClient customer = await CustomerAsync("sam@example.com", "Sam Baker");
        int order = await OrderAsync(await IdAsync("sam@example.com"));
        Text(await customer.GetStringAsync("/Orders")).Should().Contain("Leave a review");
        (await customer.GetStringAsync(Pass(order))).Should().Contain("value=\"Sam\"", "the full name is only used if they type it");
        email.Sent.Clear();

        (await ReviewAsync(customer, order)).StatusCode.Should().Be(HttpStatusCode.Redirect);

        email.Sent.Should().ContainSingle(m => m.To == "owner@example.com").Which.Subject.Should().Be($"New review for order #{order}");
        Text(await customer.GetStringAsync(Pass(order))).Should().Contain("Thanks for your review!").And.NotContain("Send review");
        Text(await customer.GetStringAsync("/Orders")).Should().NotContain("Leave a review");
        (await HomeAsync()).Should().NotContain(Words);

        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        Text(await owner.GetStringAsync("/Owner")).Should().Contain("</strong> to approve").And.Contain("Reviews to approve");
        Text(await owner.GetStringAsync(Content)).Should().Contain(Words).And.Contain("Show on homepage");
        int id = (await ReviewsAsync()).Single().Id;
        await owner.PostEmptyFormAsync(Content, $"{Content}?handler=ApproveReview&id={id}");

        (await HomeAsync()).Should().Contain(Words).And.Contain("Sam B.");
        Text(await owner.GetStringAsync("/Owner")).Should().NotContain("Reviews to approve");

        await owner.PostEmptyFormAsync(Content, $"{Content}?handler=DeleteTestimonial&id={id}");
        (await HomeAsync()).Should().NotContain(Words);
    }

    [TestCase(FulfillmentStatuses.Pending, PaymentStatuses.Paid)]
    [TestCase(FulfillmentStatuses.NoShow, PaymentStatuses.Paid)]
    [TestCase(FulfillmentStatuses.Collected, PaymentStatuses.Refunded)]
    public async Task OnlyAPickedUpOrderCanBeReviewed(string fulfillment, string payment)
    {
        HttpClient customer = await CustomerAsync("sam@example.com");
        int order = await OrderAsync(await IdAsync("sam@example.com"), o => (o.FulfillmentStatus, o.PaymentStatus) = (fulfillment, payment));

        (await customer.GetStringAsync(Pass(order))).Should().NotContain("Send review");
        (await ReviewAsync(customer, order)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ReviewsAsync()).Should().BeEmpty();
    }

    [Test]
    public async Task NobodyCanReviewSomeoneElsesOrder()
    {
        await CustomerAsync("sam@example.com");
        int order = await OrderAsync(await IdAsync("sam@example.com"));
        HttpClient stranger = await CustomerAsync("other@example.com");

        (await stranger.PostFormAsync("/Orders", Fields(Words), Pass(order) + "?handler=Review")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        (await ReviewsAsync()).Should().BeEmpty();
    }

    [Test]
    public async Task AGuestReviewsFromTheirLinkAndOnlyOnce()
    {
        int order = await OrderAsync(Order.GuestPrefix + "1", o => (o.GuestName, o.GuestEmail, o.GuestKey) = ("Gail", "gail@example.com", "secretkey"));
        HttpClient guest = factory.CreateBrowser();
        string page = Pass(order) + "?key=secretkey", send = page + "&handler=Review";
        var form = await guest.GetStringAsync(page);
        form.Should().Contain("Send review");

        (await guest.PostFormAsync(page, Fields(Words), send)).StatusCode.Should().Be(HttpStatusCode.Redirect);
        await guest.PostFormAsync(page, Fields("Again"), send);

        Testimonial review = (await ReviewsAsync()).Should().ContainSingle().Subject;
        (review.Quote, review.IsApproved, review.OrderId).Should().Be((Words, false, order));
    }

    [Test]
    public async Task AnEmptyReviewIsNotSent()
    {
        HttpClient customer = await CustomerAsync("sam@example.com");
        int order = await OrderAsync(await IdAsync("sam@example.com"));

        Text(await (await ReviewAsync(customer, order, " ")).Content.ReadAsStringAsync()).Should().Contain("Write a few words first.").And.Contain("Sam B.");
        (await ReviewsAsync()).Should().BeEmpty();
    }

    [Test]
    public async Task TheOwnerCannotRewriteACustomersWords()
    {
        HttpClient customer = await CustomerAsync("sam@example.com");
        int order = await OrderAsync(await IdAsync("sam@example.com"));
        await ReviewAsync(customer, order);
        int id = (await ReviewsAsync()).Single().Id;
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        (await owner.PostFormAsync(Content, new Dictionary<string, string> { ["input.Quote"] = "Changed" }, $"{Content}?handler=Testimonial&id={id}"))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);

        (await ReviewsAsync()).Single().Quote.Should().Be(Words);
    }

    [Test]
    public async Task DeletingAnAccountTakesItsReviewAlong()
    {
        HttpClient customer = await CustomerAsync("sam@example.com");
        int order = await OrderAsync(await IdAsync("sam@example.com"));
        await ReviewAsync(customer, order);
        using IServiceScope scope = factory.Services.CreateScope();
        var user = (await scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>().FindByEmailAsync("sam@example.com"))!;
        var data = scope.ServiceProvider.GetRequiredService<AccountData>();

        (await data.CopyAsync(user)).Reviews.Should().ContainSingle().Which.Should().Contain(Words);
        (await data.DeleteAsync(user)).Succeeded.Should().BeTrue();

        (await ReviewsAsync()).Should().BeEmpty();
        (await factory.QueryDbAsync(db => db.Orders.CountAsync())).Should().Be(1);
    }

    private static string Pass(int order) => $"/Orders/Confirmation/{order}";

    private static Dictionary<string, string> Fields(string words) => new() { ["Input.Words"] = words, ["Input.Name"] = "Sam B." };

    private static Task<HttpResponseMessage> ReviewAsync(HttpClient customer, int order, string words = Words) =>
        customer.PostFormAsync(Pass(order), Fields(words), Pass(order) + "?handler=Review");

    private async Task<HttpClient> CustomerAsync(string address, string? name = null)
    {
        HttpClient customer = factory.CreateBrowser();
        await customer.RegisterAsync(address, fullName: name);
        return customer;
    }

    private Task<string> IdAsync(string address) => factory.QueryDbAsync(db => db.Users.Where(u => u.Email == address).Select(u => u.Id).SingleAsync());

    private async Task<int> OrderAsync(string customer, Action<Order>? change = null)
    {
        var order = new Order
        {
            CustomerId = customer, PickupDate = new DateOnly(2026, 1, 3), PaymentStatus = PaymentStatuses.Paid, FulfillmentStatus = FulfillmentStatuses.Collected,
            Items = [new OrderItem { ProductName = "Classic roll", Quantity = 2, UnitPriceCents = 425 }]
        };
        change?.Invoke(order);
        await factory.WithDbAsync(async db =>
        {
            db.Orders.Add(order);
            await db.SaveChangesAsync();
        });
        return order.Id;
    }

    private Task<List<Testimonial>> ReviewsAsync() => factory.QueryDbAsync(db => db.Testimonials.AsNoTracking().ToListAsync());

    private async Task<string> HomeAsync() => Text(await (await factory.CreateAlertedCustomerBrowserAsync()).GetStringAsync("/"));

    private static string Text(string html) => WebUtility.HtmlDecode(html);
}
