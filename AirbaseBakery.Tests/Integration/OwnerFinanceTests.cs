using System.Net;
using System.Text.RegularExpressions;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.Tests.TestSupport;
using AirbaseBakery.UI.Infrastructure;
using AirbaseBakery.UI.Pages.Owner;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AirbaseBakery.Tests;

/// <summary>Manual payments (cash and custom orders) and purchases feed the owner's sales and profit figures.</summary>
[Category("Integration")]
[Category("Owner")]
[Category("Payments")]
public class OwnerFinanceTests
{
    private const string Financials = "/Owner/Financials";

    // Yesterday: never "in the future" in any time zone.
    private static readonly string Yesterday = DateTime.UtcNow.AddDays(-1).ToString("yyyy-MM-dd");

    private static async Task<HttpResponseMessage> AddPaymentAsync(HttpClient client, int productId) =>
        await client.PostFormAsync(
            Financials,
            new Dictionary<string, string>
            {
                ["QuickPayment.Amount"] = "36.50", ["QuickPayment.Date"] = Yesterday, ["QuickPayment.ProductId"] = productId.ToString(),
                ["QuickPayment.Quantity"] = "8", ["QuickPayment.Customer"] = "Sarah", ["QuickPayment.Note"] = "Baby shower rolls"
            },
            "/Owner/Financials?handler=AddQuickPayment");

    private static async Task<int> SeedRollAsync(StoreFactory factory)
    {
        int id = 0;
        await factory.WithDbAsync(async db =>
        {
            var roll = new Product
                { Name = "Maple pecan roll", PriceCents = 450, UnitCostCents = 100, IsAvailable = true, ImagePath = "roll.png", };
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
        (await client.GetStringAsync(Financials)).Should().Contain(">Maple pecan roll</option>");

        using HttpResponseMessage added = await AddPaymentAsync(client, rollId);

        added.Location().Should().Contain(Financials).And.EndWith("#ledger");
        (await client.GetStringAsync("/Owner")).Should().Contain("$36.50");
        (await factory.QueryDbAsync(db => db.ManualPayments.SingleAsync())).UnitCostCents.Should()
            .Be(100, "the bake's cost is snapshotted onto the payment");
        (await client.GetStringAsync("/Owner/Financials")).Should()
            .Contain("Maple pecan roll")
            .And.Contain("$28.50", "$36.50 less 8 x $1.00 cost");
        WebUtility.HtmlDecode(await client.GetStringAsync(Financials)).Should().Contain("Baby shower rolls").And.Contain("8× Maple pecan roll");
    }

    [Test]
    public async Task ProductsStartWithTheMostSold()
    {
        using var factory = new StoreFactory();
        DateOnly day = DateOnly.Parse(Yesterday);
        await factory.WithDbAsync(async db =>
        {
            db.ManualPayments.AddRange(
                new ManualPayment { Date = day, ProductName = "Fancy Roll", Quantity = 2, AmountCents = 9000 },
                new ManualPayment { Date = day, ProductName = "Classic Roll", Quantity = 5, AmountCents = 2000 },
                new ManualPayment { Date = day, ProductName = "Classic Roll", Quantity = 4, AmountCents = 1600 });
            await db.SaveChangesAsync();
        });
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        string page = await owner.GetStringAsync("/Owner/Financials");

        string.Join("|", ProductRows(page).Select(r => Regex.Match(r, "data-name=\"([^\"]+)\"").Groups[1].Value)).Should().Be("Classic Roll|Fancy Roll");
        ProductRows(page)[0].Should().Contain("data-units=\"9\"").And.Contain("Cost missing").And.Contain("data-profit=\"\"", "a profit that isn't known isn't zero");
    }

    [Test]
    public async Task PaymentsAndCostsCanBeDeletedFromTheLedgerButWebsiteOrdersCannot()
    {
        using var factory = new StoreFactory();
        DateOnly day = DateOnly.Parse(Yesterday);
        await factory.WithDbAsync(async db =>
        {
            db.ManualPayments.Add(new ManualPayment { Date = day, ProductName = "Cash Roll", Quantity = 6, AmountCents = 3000 });
            db.Purchases.Add(new Purchase { Date = day, Description = "Boxes", AmountCents = 900 });
            db.Orders.Add(new Order
            {
                CustomerId = "guest:1", PickupDate = day, PaymentStatus = PaymentStatuses.Paid, PaidAt = DateTimeOffset.UtcNow.AddDays(-1),
                Items = [new OrderItem { ProductName = "Online Roll", Quantity = 1, UnitPriceCents = 500 }]
            });
            await db.SaveChangesAsync();
        });
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        string address = $"/Owner/Financials?range=custom&from={day.AddDays(-3):yyyy-MM-dd}&to={Yesterday}";

        List<string> rows = LedgerRows(await owner.GetStringAsync(address));
        rows.Should().HaveCount(3);
        rows.Single(r => r.Contains("Online Roll")).Should().NotContain("<button");
        await DeleteAsync("Cash Roll", "Delete this $30.00 payment?");
        await DeleteAsync("Boxes", "Delete this cost from your log?");

        LedgerRows(await owner.GetStringAsync(address)).Should().ContainSingle().Which.Should().Contain("Online Roll");
        (await factory.QueryDbAsync(db => db.ManualPayments.CountAsync())).Should().Be(0);
        (await factory.QueryDbAsync(db => db.Purchases.CountAsync())).Should().Be(0);

        async Task DeleteAsync(string what, string question)
        {
            string row = rows.Single(r => r.Contains(what));
            row.Should().Contain($"data-confirm=\"{question}\"").And.MatchRegex($"aria-label=\"Delete [^\"]*{what}");
            using HttpResponseMessage deleted = await owner.PostFormAsync(address, [], DeleteAddress(row));
            deleted.Location().Should().EndWith(address + "#ledger", "the same dates stay chosen");
        }
    }

    [Test]
    public async Task OlderLedgerRowsCanBeDeletedToo()
    {
        using var factory = new StoreFactory();
        DateOnly day = DateOnly.Parse(Yesterday);
        await factory.WithDbAsync(async db =>
        {
            db.ManualPayments.AddRange(Enumerable.Range(0, 20).Select(i =>
                new ManualPayment { Date = day.AddDays(-i), ProductName = $"Roll no. {i}.", Quantity = 1, AmountCents = 500 }));
            await db.SaveChangesAsync();
        });
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        string page = await owner.GetStringAsync("/Owner/Financials");
        List<string> older = LedgerRows(page[page.IndexOf("id=\"ledger-older\"", StringComparison.Ordinal)..]);
        older.Should().HaveCount(10);
        await owner.PostFormAsync("/Owner/Financials", [], DeleteAddress(older[^1]));

        (await factory.QueryDbAsync(db => db.ManualPayments.Select(p => p.ProductName).ToListAsync())).Should()
            .HaveCount(19).And.NotContain("Roll no. 19.");
    }

    [Test]
    public async Task OnlyTheOwnerCanDeletePayments()
    {
        using var factory = new StoreFactory();
        await factory.WithDbAsync(async db =>
        {
            db.ManualPayments.Add(new ManualPayment { Date = DateOnly.Parse(Yesterday), ProductName = "Cash Roll", Quantity = 1, AmountCents = 500 });
            await db.SaveChangesAsync();
        });
        int id = await factory.QueryDbAsync(db => db.ManualPayments.Select(p => p.Id).SingleAsync());
        string delete = $"/Owner/Financials?handler=DeletePayment&id={id}";
        HttpClient client = factory.CreateBrowser();

        (await client.PostFormAsync("/Contact", [], delete)).Location().Should().Contain("/Identity/Account/Login");
        await client.RegisterAsync("customer@example.com");
        (await client.PostFormAsync("/Contact", [], delete)).Location().Should().Contain("AccessDenied");

        (await factory.QueryDbAsync(db => db.ManualPayments.CountAsync())).Should().Be(1);
    }

    [Test]
    public async Task TheOldRecordedPaymentsAddressOpensFinancials()
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        (await owner.GetAsync("/Owner/Orders?tab=payments")).Location().Should().EndWith("/Owner/Financials#ledger");
        (await owner.GetStringAsync("/Owner/Orders?tab=all")).Should().NotContain("Recorded payments");
    }

    [TestCase("all", -400, 0)]
    [TestCase("90d", -89, 0)]
    [TestCase("30d", -29, 0)]
    public async Task ChoosingARangeFillsInItsDates(string range, int from, int to)
    {
        using var factory = new StoreFactory();
        using IServiceScope scope = factory.Services.CreateScope();
        DateOnly today = scope.ServiceProvider.GetRequiredService<StoreCalendar>().Today;
        await factory.WithDbAsync(async db =>
        {
            db.Purchases.Add(new Purchase { Date = today.AddDays(-400), Description = "Mixer", AmountCents = 900 });
            await db.SaveChangesAsync();
        });
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        (await owner.GetStringAsync($"/Owner/Financials?range={range}")).Should()
            .MatchRegex($"(?s)id=\"fin-from\"[^>]*value=\"{today.AddDays(from):yyyy-MM-dd}\".*id=\"fin-to\"[^>]*value=\"{today.AddDays(to):yyyy-MM-dd}\"");
    }

    private static List<string> LedgerRows(string page) =>
        Regex.Matches(page, "(?s)<tr[^>]*data-amount.*?</tr>").Select(m => WebUtility.HtmlDecode(m.Value)).ToList();

    private static string DeleteAddress(string row) => Regex.Match(row, "formaction=\"([^\"]+)\"").Groups[1].Value;

    private static List<string> ProductRows(string page) =>
        Regex.Matches(page, "(?s)<tr[^>]*data-units.*?</tr>").Select(m => m.Value).Where(r => r.Contains("data-name=")).ToList();

    [TestCase(10, 0)]
    [TestCase(32, 22)]
    public async Task ProductsShowTenAtATime(int bakes, int onOtherPages)
    {
        using var factory = new StoreFactory();
        await factory.WithDbAsync(async db =>
        {
            db.ManualPayments.AddRange(Enumerable.Range(1, bakes).Select(i =>
                new ManualPayment { Date = DateOnly.Parse(Yesterday), ProductName = $"Roll no. {i}.", Quantity = 100 - i, AmountCents = 500 }));
            await db.SaveChangesAsync();
        });
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        string page = await owner.GetStringAsync("/Owner/Financials");
        page = page[page.IndexOf("id=\"products\"", StringComparison.Ordinal)..page.IndexOf("id=\"purchases\"", StringComparison.Ordinal)];

        ProductRows(page).Should().HaveCount(bakes);
        ProductRows(page[page.IndexOf("<template", StringComparison.Ordinal)..]).Should().HaveCount(onOtherPages);
        Regex.IsMatch(page, "data-grid-pager[^>]* hidden").Should().Be(onOtherPages == 0);
        page.Should().Contain(onOtherPages == 0 ? "Page 1 of 1<" : "Page 1 of 4<");
    }

    [Test]
    public async Task MissingCostsPointOnlyToWhatIsMissing()
    {
        using var factory = new StoreFactory();
        await factory.WithDbAsync(async db =>
        {
            db.ManualPayments.Add(new ManualPayment { Date = DateOnly.Parse(Yesterday), ProductName = "Cash Roll", Quantity = 8, AmountCents = 3650 });
            await db.SaveChangesAsync();
        });
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        string page = await owner.GetStringAsync("/Owner/Financials");
        page.Should().Contain("1 recorded payment doesn").And.Contain("Fix recorded payments").And.NotContain("Fix orders");
        (await owner.GetStringAsync(Financials)).Should().Contain(">Cost missing</summary>");

        int id = await factory.QueryDbAsync(db => db.ManualPayments.Select(p => p.Id).SingleAsync());
        await owner.PostFormAsync(Financials, new Dictionary<string, string> { ["unitCost"] = "1.00" }, $"/Owner/Financials?handler=PaymentCost&id={id}");
        (await owner.GetStringAsync(Financials)).Should().NotContain("Cost missing").And.Contain("Cost $8.00").And.Contain("value=\"1.00\"", "the cost of one is multiplied by how many they bought").And.Contain("Delete");

        await factory.WithDbAsync(async db =>
        {
            db.Orders.Add(new Order
            {
                CustomerId = "guest:1", PickupDate = DateOnly.Parse(Yesterday), PaymentStatus = PaymentStatuses.Paid,
                PaidAt = DateTimeOffset.UtcNow.AddDays(-1),
                Items = [new OrderItem { ProductName = "Online Roll", Quantity = 1, UnitPriceCents = 500 }]
            });
            await db.SaveChangesAsync();
        });
        page = await owner.GetStringAsync("/Owner/Financials");
        page.Should().Contain("1 order doesn").And.Contain("Fix orders").And.NotContain("Fix recorded payments");
        (await owner.GetStringAsync("/Owner/Orders?tab=cost")).Should().Contain("Online Roll").And.Contain("Cost missing");
    }

    [Test]
    public void FlowColorsTakeTurnsAndLeaveTheFullAccentToProfit()
    {
        MoneyFlow.ColorFor(0).Should().Contain("primary) 100%");
        MoneyFlow.ColorFor(1).Should().Contain("secondary) 100%");
        MoneyFlow.ColorFor(2).Should().Contain("primary)").And.Contain("surface", "it gets lighter first");
        MoneyFlow.ColorFor(4).Should().Contain("primary)").And.Contain("black", "then darker");

        // Online sales or baking costs, plus every type the owner can choose.
        Enumerable.Range(0, PaymentMethods.All.Count + 1).Select(i => MoneyFlow.ColorFor(i)).Should().OnlyHaveUniqueItems();
        Enumerable.Range(0, PurchaseCategories.All.Count + 1).Select(i => MoneyFlow.ColorFor(i, besideProfit: true)).Should()
            .OnlyHaveUniqueItems().And.NotContain(MoneyFlow.ColorFor(1), "that one is for profit");
    }

    [Test]
    public void MoneyFlowAddsUpFromHowPeoplePaidToWhatIsKept()
    {
        MoneyFlow flow = MoneyFlow.Build(Amounts(("Cash", 3000), ("Online", 7000)), Amounts(("Packaging", 1000), ("Baking costs", 2500), ("Marketing", 0)));

        FlowOf(flow).Should().Equal(
            ("Online", "Sales", 7000), ("Cash", "Sales", 3000), ("Sales", "What you keep", 6500), ("Sales", "Costs", 3500),
            ("Costs", "Baking costs", 2500), ("Costs", "Packaging", 1000));
        MoneyFlow.Node kept = flow.Nodes.Single(n => n.Label == MoneyFlow.Kept);
        (kept.Amount, kept.Share, flow.ShareOf).Should().Be(("$65.00", "65%", "sales"));
        ShouldBalance(flow);
    }

    [Test]
    public void MoneyFlowShowsCostsThatSalesDidNotCover()
    {
        MoneyFlow flow = MoneyFlow.Build(Amounts(("Cash", 1000)), Amounts(("Equipment", 3000), ("Packaging", 1000)));

        FlowOf(flow).Should().Equal(
            ("Cash", "Sales", 1000), ("Sales", "Costs", 1000), ("Uncovered costs", "Costs", 3000),
            ("Costs", "Equipment", 3000), ("Costs", "Packaging", 1000));
        flow.ShareOf.Should().Be("costs", "a share of sales would pass 100%");
        ShouldBalance(flow);
    }

    [Test]
    public void MoneyFlowCopesWithOnlyOneSideOrNothing()
    {
        FlowOf(MoneyFlow.Build(Amounts(("Cash", 1000)), [])).Should().Equal(("Cash", "Sales", 1000), ("Sales", "What you keep", 1000));
        FlowOf(MoneyFlow.Build([], Amounts(("Equipment", 500)))).Should().Equal(("Uncovered costs", "Equipment", 500));
        FlowOf(MoneyFlow.Build(Amounts(("Cash", 500)), Amounts(("Equipment", 500)))).Should()
            .Equal(("Cash", "Sales", 500), ("Sales", "Equipment", 500));
        MoneyFlow.Build([], []).Nodes.Should().BeEmpty();
    }

    [Test]
    public async Task MoneyFlowIsReadableWithoutThePictureOrSaysThereIsNothingYet()
    {
        using var factory = new StoreFactory();
        int rollId = await SeedRollAsync(factory);
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        (await owner.GetStringAsync("/Owner/Financials")).Should().Contain("Your money picture will appear here").And.NotContain("id=\"finance-flow\"");

        await AddPaymentAsync(owner, rollId);

        (await owner.GetStringAsync("/Owner/Financials")).Should().Contain("id=\"finance-flow\"")
            .And.MatchRegex(@"<td[^>]*>Sales</td>\s*<td[^>]*>What you keep</td>\s*<td[^>]*>\$28\.50</td>\s*<td[^>]*>78\.1%</td>")
            .And.MatchRegex(@"<td[^>]*>Sales</td>\s*<td[^>]*>Baking costs</td>\s*<td[^>]*>\$8\.00</td>");
    }

    private static KeyValuePair<string, long>[] Amounts(params (string Label, long Cents)[] amounts) =>
        [.. amounts.Select(a => KeyValuePair.Create(a.Label, a.Cents))];

    private static IEnumerable<(string From, string To, long Cents)> FlowOf(MoneyFlow flow) =>
        flow.Links.Select(l => (flow.Nodes[l.From].Label, flow.Nodes[l.To].Label, l.Cents));

    /// <summary>Everything joined to a node, on either side, adds up to the node.</summary>
    private static void ShouldBalance(MoneyFlow flow)
    {
        for (int i = 0; i < flow.Nodes.Count; i++)
        {
            foreach (IGrouping<bool, MoneyFlow.Link> side in flow.Links.Where(l => l.From == i || l.To == i).GroupBy(l => l.From == i))
            {
                side.Sum(l => l.Cents).Should().Be(flow.Nodes[i].Cents, flow.Nodes[i].Label);
            }
        }
    }

    [Test]
    public async Task ANewPriceOrCostNeverChangesPastSales()
    {
        using var factory = new StoreFactory();
        int rollId = await SeedRollAsync(factory);
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        await factory.WithDbAsync(async db =>
        {
            db.Orders.Add(new Order
            {
                CustomerId = "someone", PickupDate = new DateOnly(2099, 1, 1), PaymentStatus = PaymentStatuses.Paid,
                CreatedAt = DateTimeOffset.UtcNow.AddDays(-1), PaidAt = DateTimeOffset.UtcNow.AddDays(-1),
                Items = [new OrderItem { ProductId = rollId, ProductName = "Maple pecan roll", Quantity = 4, UnitPriceCents = 450, UnitCostCents = 100 }]
            });
            await db.SaveChangesAsync();
        });
        await AddPaymentAsync(owner, rollId);
        (List<string> Bakes, List<string> Sales) before = await FiguresAsync();
        before.Bakes.Should().ContainSingle().Which.Should().Contain("data-sales=\"5450\"").And.Contain("data-costs=\"1200\"");

        Dictionary<string, string> form = new()
        {
            ["Input.Id"] = $"{rollId}", ["Input.Name"] = "Maple pecan roll", ["Input.Price"] = "9.00", ["Input.UnitCost"] = "3.00",
            ["Input.MinimumQuantity"] = "1", ["Input.CostFromRecipe"] = "false"
        };
        await owner.PostFormAsync($"/Owner/ProductEdit?id={rollId}", form);
        (await factory.QueryDbAsync(db => db.Products.SingleAsync())).Should().Match<Product>(p => p.PriceCents == 900 && p.UnitCostCents == 300);
        (await FiguresAsync()).Should().BeEquivalentTo(before, "the form's new price and cost are for new sales");

        // The cost now comes from the recipe, and what an ingredient costs changes.
        await factory.WithDbAsync(async db =>
        {
            Product roll = await db.Products.Include(p => p.RecipeIngredients).SingleAsync();
            roll.CostFromRecipe = true;
            roll.RecipeIngredients.Add(new ProductIngredient { Name = "Butter", Quantity = 1, PerRolls = 1, Unit = "lbs", Category = IngredientCategories.Dairy });
            db.PantryItems.Add(new PantryItem { Name = "Butter", Unit = "lbs", Category = IngredientCategories.Dairy, PackageAmount = 1, PackageUnit = "lbs", PackagePriceCents = 700 });
            await db.SaveChangesAsync();
        });
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<Pantry>().UpdateCostsAsync();
        }

        (await factory.QueryDbAsync(db => db.Products.SingleAsync())).UnitCostCents.Should().Be(700);
        (await FiguresAsync()).Should().BeEquivalentTo(before, "ingredient prices are for new sales too");

        async Task<(List<string>, List<string>)> FiguresAsync()
        {
            string page = await owner.GetStringAsync(Financials);
            return (ProductRows(page),
                LedgerRows(page).Select(r => string.Join(' ', Regex.Matches(r, @"\$[\d,.]+").Select(m => m.Value))).ToList());
        }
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
            Financials,
            new Dictionary<string, string> { ["unitCost"] = "1.50", },
            $"/Owner/Financials?handler=PaymentCost&id={payment.Id}");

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
            Financials,
            new Dictionary<string, string>
            {
                ["QuickPayment.Amount"] = "5", ["QuickPayment.Date"] = Yesterday, ["QuickPayment.ProductId"] = string.Empty,
                ["QuickPayment.Quantity"] = "1"
            },
            "/Owner/Financials?handler=AddQuickPayment");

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
