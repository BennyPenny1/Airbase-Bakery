using System.Net;
using System.Text;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Tests;

[Category("Integration")]
[Category("Pricing")]
public class DynamicPricingTests
{
    private static Dictionary<string, string> RollingProductFields(int? id = null)
    {
        var fields = new Dictionary<string, string>
        {
            ["Input.Name"] = "Cinnamon Swirl",
            ["Input.Price"] = "5.00",
            ["Input.MinimumQuantity"] = "4",
            ["Input.UnitCost"] = "1.00",
            ["Input.IsAvailable"] = "true",
            ["Input.RollingPricingEnabled"] = "true",
            ["Input.RollingPriceStartQuantity"] = "4",
            ["Input.RollingAdditionalPrice"] = "3.50",
        };
        if (id is { } existingId)
        {
            fields["Input.Id"] = existingId.ToString();
        }

        return fields;
    }

    private static async Task<int> SeedRollingProductAsync(
        StoreFactory factory,
        string name = "Cinnamon Swirl",
        int priceCents = 500,
        int minimumQuantity = 4,
        int startQty = 4,
        int extraCents = 350,
        int? unitCostCents = 100)
    {
        int id = 0;
        await factory.WithDbAsync(async db =>
        {
            var product = new Product
            {
                Name = name,
                PriceCents = priceCents,
                MinimumQuantity = minimumQuantity,
                RollingPriceStartQuantity = startQty,
                RollingAdditionalPriceCents = extraCents,
                UnitCostCents = unitCostCents,
                IsAvailable = true,
            };
            PickupDay? day = await db.PickupDays.SingleOrDefaultAsync(d => d.Date == StoreFactory.OpenPickupDate);
            if (day is null)
            {
                day = new PickupDay { Date = StoreFactory.OpenPickupDate, IsPublished = true, };
                db.PickupDays.Add(day);
            }

            day.Items.Add(new PickupDayItem { Product = product, });
            await db.SaveChangesAsync();
            id = product.Id;
        });
        return id;
    }

    private static async Task<HttpResponseMessage> PostWebhookAsync(HttpClient client, string payload)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/stripe/webhook")
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("Stripe-Signature", FakeStripe.Sign(payload));
        return await client.SendAsync(request);
    }

    [Test]
    public async Task OwnerConfiguresValidatesAndDisablesRollingPricing()
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        // Save valid rolling pricing
        using HttpResponseMessage created =
            await owner.PostFormAsync("/Owner/ProductEdit", RollingProductFields(), "/Owner/ProductEdit");
        created.Location().Should().Be("/Owner/Products");

        Product product = await factory.QueryDbAsync(db => db.Products.SingleAsync());
        product.RollingPriceStartQuantity.Should().Be(4);
        product.RollingAdditionalPriceCents.Should().Be(350);

        (await owner.GetStringAsync("/Owner/Products")).Should()
            .Contain("$5.00")
            .And.Contain("then $3.50 after 4");

        (await owner.GetStringAsync($"/Owner/ProductEdit/{product.Id}")).Should()
            .Contain("value=\"4\"")
            .And.Contain("value=\"3.50\"");

        // Reject invalid rolling pricing (>= base price and out-of-range start qty)
        string editor = $"/Owner/ProductEdit/{product.Id}";
        Dictionary<string, string> invalidFields = RollingProductFields(product.Id);
        invalidFields["Input.RollingPriceStartQuantity"] = "0";
        invalidFields["Input.RollingAdditionalPrice"] = "5.00";

        using HttpResponseMessage invalid = await owner.PostFormAsync(editor, invalidFields, editor);
        invalid.StatusCode.Should().Be(HttpStatusCode.OK);
        (await invalid.Content.ReadAsStringAsync()).Should()
            .Contain("between 1 and 99")
            .And.Contain("below the regular price");

        product = await factory.QueryDbAsync(db => db.Products.SingleAsync());
        product.RollingPriceStartQuantity.Should().Be(4);
        product.RollingAdditionalPriceCents.Should().Be(350);

        // Disable rolling pricing clears both values
        Dictionary<string, string> disabledFields = RollingProductFields(product.Id);
        disabledFields["Input.RollingPricingEnabled"] = "false";
        using HttpResponseMessage disabled = await owner.PostFormAsync(editor, disabledFields, editor);
        disabled.Location().Should().Be("/Owner/Products");

        product = await factory.QueryDbAsync(db => db.Products.SingleAsync());
        product.RollingPriceStartQuantity.Should().BeNull();
        product.RollingAdditionalPriceCents.Should().BeNull();
    }

    [Test]
    public async Task DuplicatingProductCopiesRollingPricing()
    {
        using var factory = new StoreFactory();
        int sourceId = await SeedRollingProductAsync(factory);
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        using HttpResponseMessage duplicated =
            await owner.PostEmptyFormAsync("/Owner/Products", $"/Owner/Products?handler=Duplicate&id={sourceId}");
        duplicated.StatusCode.Should().Be(HttpStatusCode.Redirect);

        Product copy = await factory.QueryDbAsync(db => db.Products.SingleAsync(p => p.Id != sourceId));
        copy.RollingPriceStartQuantity.Should().Be(4);
        copy.RollingAdditionalPriceCents.Should().Be(350);
    }

    [Test]
    public async Task CatalogShowsRollingPricingOfferAndSubtleNudge()
    {
        using var factory = new StoreFactory();
        int fourPack = await SeedRollingProductAsync(factory, name: "Four-Pack Swirl", minimumQuantity: 4, startQty: 4, extraCents: 350);
        int single = await SeedRollingProductAsync(factory, name: "Single Swirl", minimumQuantity: 2, startQty: 4, extraCents: 350);
        await factory.WithDbAsync(async db =>
        {
            db.PickupDays.Add(new PickupDay
            {
                Date = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(10), IsPublished = true, CreatedAt = DateTimeOffset.UtcNow,
                Items = [new PickupDayItem { ProductId = fourPack }, new PickupDayItem { ProductId = single }]
            });
            await db.SaveChangesAsync();
        });
        HttpClient client = factory.CreateBrowser();

        string catalog = WebUtility.HtmlDecode(await client.GetStringAsync("/Catalog"));

        catalog.Should()
            .Contain("4 rolls for $20.00")
            .And.Contain("$3.50/roll")
            .And.Contain("data-rolling-pricing")
            .And.Contain("Add 1 more for $3.50 (save $1.50)")
            .And.Contain("First 4 at $5.00/roll")
            .And.Contain("Add 3 more for $3.50/roll extras");
    }

    [Test]
    public async Task CartComputesRollingTotalsSavingsAndQuickAddNudge()
    {
        using var factory = new StoreFactory();
        int rollId = await SeedRollingProductAsync(factory);
        HttpClient client = factory.CreateBrowser();

        await client.AddToCartAsync(rollId, 4);
        string atThreshold = WebUtility.HtmlDecode(await client.GetStringAsync("/Cart"));
        atThreshold.Should()
            .Contain("$20.00")
            .And.Contain("Add 1 more roll for just")
            .And.Contain("+1 for $3.50")
            .And.NotContain("Volume savings");

        // Use the quick-add +1 update to 5 rolls ($23.50, saving $1.50)
        await client.PostFormAsync(
            "/Cart",
            new Dictionary<string, string> { ["productId"] = rollId.ToString(), ["quantity"] = "5", },
            "/Cart?handler=Update");

        string withFive = WebUtility.HtmlDecode(await client.GetStringAsync("/Cart"));
        withFive.Should()
            .Contain("$23.50")
            .And.Contain("$25.00")
            .And.Contain("4 × $5.00 + 1 × $3.50")
            .And.Contain("Saved $1.50")
            .And.Contain("Volume savings")
            .And.Contain("−$1.50");

        // Update to 7 rolls ($30.50, non-divisible into integer unit cents)
        await client.PostFormAsync(
            "/Cart",
            new Dictionary<string, string> { ["productId"] = rollId.ToString(), ["quantity"] = "7", },
            "/Cart?handler=Update");

        string withSeven = WebUtility.HtmlDecode(await client.GetStringAsync("/Cart"));
        withSeven.Should()
            .Contain("$30.50")
            .And.Contain("$35.00")
            .And.Contain("Saved $4.50")
            .And.Contain("−$4.50");
    }

    [Test]
    public async Task CheckoutPersistsExactNonDivisibleLineTotalAcrossStripeOrdersAndFinancials()
    {
        var stripe = FakeStripe.Accepting();
        using var factory = new StoreFactory(FakeStripe.Settings(), stripeHandler: stripe);
        int rollId = await SeedRollingProductAsync(factory, unitCostCents: 100);

        HttpClient customer = factory.CreateBrowser();
        await customer.RegisterAsync("buyer@example.com");
        await customer.AddToCartAsync(rollId, 7);

        using HttpResponseMessage checkout = await customer.CheckoutAsync();
        checkout.StatusCode.Should().Be(HttpStatusCode.Redirect);
        checkout.Location().Should().StartWith("/Checkout?orderId=");
        int orderId = int.Parse(checkout.Location()!["/Checkout?orderId=".Length..]);

        // Stripe PaymentIntent charged exact 3050 cents ($30.50)
        FakeStripe.Call create = stripe.Calls.Should().ContainSingle(c => c.Method == HttpMethod.Post).Subject;
        create.Form["amount"].Should().Be("3050");

        Order order = await factory.QueryDbAsync(db => db.Orders.Include(o => o.Items).SingleAsync());
        order.Items.Single().LineTotalCents.Should().Be(3050);
        order.SubtotalCents.Should().Be(3050);
        order.TotalCents.Should().Be(3050);

        // Checkout page shows exact total and volume pricing label (not "7 × $5.00")
        string checkoutHtml = WebUtility.HtmlDecode(await customer.GetStringAsync($"/Checkout?orderId={orderId}"));
        checkoutHtml.Should()
            .Contain("$30.50")
            .And.Contain("7 rolls (volume pricing)")
            .And.NotContain("7 × $5.00");

        // Mark order paid via verified Stripe webhook for exact 3050 cents
        string payload = StripePayloads.PaymentIntentEvent(
            "evt_rolling_paid",
            "payment_intent.succeeded",
            order.StripePaymentIntentId!,
            3050);
        using HttpResponseMessage hookResponse = await PostWebhookAsync(factory.CreateBrowser(), payload);
        hookResponse.StatusCode.Should().Be(HttpStatusCode.OK);

        // Customer receipt & order history reflect exact $30.50
        (await customer.GetStringAsync($"/CheckoutResult?orderId={orderId}")).Should()
            .Contain("$30.50")
            .And.Contain("volume pricing");
        (await customer.GetStringAsync("/Orders")).Should()
            .Contain("$30.50")
            .And.Contain("volume pricing");

        // Owner dashboard, orders, and financials reflect exact $30.50 revenue and $23.50 margin ($30.50 - 7 * $1.00)
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        (await owner.GetStringAsync("/Owner/Orders?tab=all")).Should()
            .Contain("$30.50 total, volume pricing");
        (await owner.GetStringAsync("/Owner")).Should().Contain("$30.50");
        (await owner.GetStringAsync("/Owner/Financials")).Should()
            .Contain("$30.50")
            .And.Contain("$23.50");
    }

    [Test]
    public async Task PromoCodeStacksOnRollingDiscountedSubtotal()
    {
        var stripe = FakeStripe.Accepting();
        using var factory = new StoreFactory(FakeStripe.Settings(), stripeHandler: stripe);
        int rollId = await SeedRollingProductAsync(factory);
        await factory.WithDbAsync(async db =>
        {
            db.PromoCodes.Add(new PromoCode
            {
                Code = "SAVE10",
                PercentOff = 10,
                IsActive = true,
                CreatedAt = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        });

        HttpClient customer = factory.CreateBrowser();
        await customer.RegisterAsync("promo-buyer@example.com");
        await customer.AddToCartAsync(rollId, 6); // 4 * $5.00 + 2 * $3.50 = $27.00 (2700 cents)

        using HttpResponseMessage checkout = await customer.PostFormAsync(
            "/Cart",
            new Dictionary<string, string>
            {
                ["PickupDate"] = "2099-01-01",
                ["PromoCode"] = "SAVE10",
            },
            "/Cart?handler=Checkout");
        checkout.StatusCode.Should().Be(HttpStatusCode.Redirect);

        // 10% of 2700 = 270 -> Total = 2430 cents
        Order order = await factory.QueryDbAsync(db => db.Orders.Include(o => o.Items).SingleAsync());
        order.SubtotalCents.Should().Be(2700);
        order.DiscountCents.Should().Be(270);
        order.TotalCents.Should().Be(2430);

        FakeStripe.Call create = stripe.Calls.Should().ContainSingle(c => c.Method == HttpMethod.Post).Subject;
        create.Form["amount"].Should().Be("2430");
    }
}
