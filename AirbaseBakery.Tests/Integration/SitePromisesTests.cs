using System.Net;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.Tests.TestSupport;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AirbaseBakery.Tests.Integration;

/// <summary>What pages say has to be what the code does (RULES.md).</summary>
public class SitePromisesTests
{
    private StoreFactory shop = null!;

    [SetUp]
    public void SetUp() => shop = new StoreFactory();

    [TearDown]
    public void TearDown() => shop.Dispose();

    [Test]
    public async Task WhilePausedNoDateLooksOpen()
    {
        await shop.SeedProductAsync();
        (await PageAsync("/Catalog")).Should().Contain("Open for orders");

        using (IServiceScope scope = shop.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<StoreCalendar>().SetOrderPauseAsync(true, null);
        }

        (await PageAsync("/Catalog")).Should().Contain("currently paused").And.NotContain("Open for orders");
        (await PageAsync("/")).Should().Contain("Orders are paused").And.NotContain("Coming soon");
    }

    [Test]
    public async Task ABakeWithoutAllergensSaysSo()
    {
        await shop.SeedProductAsync(schedule: false);
        (await PageAsync("/Catalog")).Should().Contain("Not listed for this one. Ask me before you order.");

        await shop.WithDbAsync(db => db.Products.ExecuteUpdateAsync(s => s.SetProperty(p => p.Allergens, "Wheat, milk")));
        (await PageAsync("/Catalog")).Should().Contain("Wheat, milk").And.NotContain("Not listed for this one");
    }

    [Test]
    public async Task LeftoversTooFewForAnOrderAreNotLeft()
    {
        await shop.SeedProductAsync("Classic");
        await shop.SeedProductAsync("Boxed", minimumQuantity: 6);
        await shop.WithDbAsync(async db =>
        {
            foreach (PickupDayItem item in await db.PickupDayItems.Include(i => i.Product).ToListAsync())
            {
                item.StockLimit = item.Product.Name == "Boxed" ? 3 : 8;
            }

            await db.SaveChangesAsync();
        });

        (await PageAsync("/Catalog")).Should().Contain("Only 8 left").And.NotContain("11 available");
        (await PageAsync("/")).Should().Contain("1 bake · 8 left");
    }

    [Test]
    public async Task AnOldSaleOnTheBakeItselfIsNotAdvertised()
    {
        await shop.SeedProductAsync(priceCents: 500, schedule: false);
        await shop.WithDbAsync(db => db.Products.ExecuteUpdateAsync(s => s
            .SetProperty(p => p.SalePriceCents, 300).SetProperty(p => p.SaleStartDate, new DateOnly(2020, 1, 1)).SetProperty(p => p.SaleEndDate, new DateOnly(2090, 1, 1))));

        (await PageAsync("/")).Should().Contain("$5.00").And.NotContain("$3.00");
    }

    private async Task<string> PageAsync(string path) =>
        System.Text.RegularExpressions.Regex.Replace(WebUtility.HtmlDecode(await shop.CreateBrowser().GetStringAsync(path)), @"\s+", " ");
}
