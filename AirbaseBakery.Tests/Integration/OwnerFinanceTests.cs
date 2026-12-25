using System.Net;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Tests;

/// <summary>Manual payments (cash and custom orders) and purchases feed the owner's sales and profit figures.</summary>
[Category("Integration")]
[Category("Owner")]
[Category("Payments")]
public class OwnerFinanceTests
{
    private const string PaymentsTab = "/Owner/Orders?tab=payments";

    // Yesterday: never "in the future" in any time zone.
    private static readonly string Yesterday = DateTime.UtcNow.AddDays(-1).ToString("yyyy-MM-dd");

    private static async Task<HttpResponseMessage> AddPaymentAsync(HttpClient client, int productId) =>
        await client.PostFormAsync(
            PaymentsTab,
            new Dictionary<string, string>
            {
                ["Input.Amount"] = "36.50", ["Input.Date"] = Yesterday, ["Input.ProductId"] = productId.ToString(),
                ["Input.Quantity"] = "8", ["Input.Customer"] = "Sarah", ["Input.Note"] = "Baby shower rolls"
            },
            "/Owner/Orders?handler=AddPayment");

    private static async Task<int> SeedRollAsync(StoreFactory factory)
    {
        int id = 0;
        await factory.WithDbAsync(async db =>
        {
            var roll = new Product
                { Name = "Maple pecan roll", PriceCents = 450, UnitCostCents = 100, IsAvailable = true, };
            db.Products.Add(roll);
            await db.SaveChangesAsync();
            id = roll.Id;
        });
        return id;
    }

    [Test]
    public async Task DatesPickedTheWrongWayRoundStillMakeARange()
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        (await owner.GetStringAsync("/Owner/Financials?range=custom&from=2026-12-20&to=2026-12-01")).Should()
            .MatchRegex("Dec 1(, 2026)? (–|&#x2013;) \\w*,? ?Dec 20|Dec 1.{0,40}Dec 20");
    }

    [Test]
    public async Task RecordedPaymentCountsInDashboardSalesAndFinancials()
    {
        using var factory = new StoreFactory();
        int rollId = await SeedRollAsync(factory);
        HttpClient client = await factory.CreateOwnerBrowserAsync();
        (await client.GetStringAsync(PaymentsTab)).Should().Contain(">Maple pecan roll</option>");

        using HttpResponseMessage added = await AddPaymentAsync(client, rollId);

        added.Location().Should().Be(PaymentsTab);
        (await client.GetStringAsync("/Owner")).Should().Contain("$36.50");
        (await factory.QueryDbAsync(db => db.ManualPayments.SingleAsync())).UnitCostCents.Should()
            .Be(100, "the bake's cost is snapshotted onto the payment");
        (await client.GetStringAsync("/Owner/Financials")).Should()
            .Contain("Maple pecan roll")
            .And.Contain("$28.50", "$36.50 less 8 x $1.00 cost");
        (await client.GetStringAsync(PaymentsTab)).Should().Contain("Baby shower rolls").And.Contain("8 × Maple pecan roll");
    }

    [Test]
    public async Task OwnerCanCorrectAPaymentsUnitCost()
    {
        using var factory = new StoreFactory();
        int rollId = await SeedRollAsync(factory);
        HttpClient client = await factory.CreateOwnerBrowserAsync();
        await AddPaymentAsync(client, rollId);
        ManualPayment payment = await factory.QueryDbAsync(db => db.ManualPayments.SingleAsync());

        await client.PostFormAsync(
            PaymentsTab,
            new Dictionary<string, string> { ["unitCost"] = "1.50", },
            $"/Owner/Orders?handler=PaymentCost&id={payment.Id}");

        (await factory.QueryDbAsync(db => db.ManualPayments.SingleAsync())).UnitCostCents.Should().Be(150);
    }

    [Test]
    public async Task PurchasesReduceTheProfitUnlessAlreadyIncludedInBakeCosts()
    {
        using var factory = new StoreFactory();
        int rollId = await SeedRollAsync(factory);
        HttpClient client = await factory.CreateOwnerBrowserAsync();
        await AddPaymentAsync(client, rollId);

        await AddPurchaseAsync(client, "Packaging", "3.00", includedInBakeCosts: false);
        await AddPurchaseAsync(client, "Flour", "5.00", includedInBakeCosts: true);

        (await client.GetStringAsync("/Owner/Financials")).Should()
            .Contain("Packaging")
            .And.Contain("Flour")
            .And.Contain("$25.50", "$36.50 less $8.00 bake costs less $3.00 packaging; flour is already in the bake costs");
    }

    [Test]
    public async Task CustomPaymentWithoutANoteIsRejected()
    {
        using var factory = new StoreFactory();
        HttpClient client = await factory.CreateOwnerBrowserAsync();

        using HttpResponseMessage rejected = await client.PostFormAsync(
            PaymentsTab,
            new Dictionary<string, string>
            {
                ["Input.Amount"] = "5", ["Input.Date"] = Yesterday, ["Input.ProductId"] = string.Empty,
                ["Input.Quantity"] = "1"
            },
            "/Owner/Orders?handler=AddPayment");

        rejected.StatusCode.Should().Be(HttpStatusCode.OK, "a custom order needs a note");
        (await factory.QueryDbAsync(db => db.ManualPayments.CountAsync())).Should().Be(0);
    }

    private static Task<HttpResponseMessage> AddPurchaseAsync(
        HttpClient client,
        string description,
        string amount,
        bool includedInBakeCosts)
    {
        var fields = new Dictionary<string, string>
        {
            ["Input.Date"] = Yesterday, ["Input.Description"] = description, ["Input.Amount"] = amount,
        };
        if (includedInBakeCosts)
        {
            fields["Input.IncludedInBakeCosts"] = "true";
        }

        return client.PostFormAsync("/Owner/Financials", fields, "/Owner/Financials?handler=AddPurchase");
    }
}
