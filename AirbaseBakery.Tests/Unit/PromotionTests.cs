using AirbaseBakery.Core.Cart;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;

namespace AirbaseBakery.Tests.Unit;

/// <summary>What an offer takes off a cart.</summary>
public class PromotionTests
{
    private static CartSummary Cart(params (int Id, int Price, int Quantity)[] lines) =>
        Cart(lines.Select(l => new CartLine(l.Id, $"Bake {l.Id}", null, l.Price, l.Quantity)).ToArray());

    private static CartSummary Cart(params CartLine[] lines) => new(lines, []);

    private static PromoCode BuyThreeGetOne => new() { Code = "X", BuyQuantity = 3, FreeQuantity = 1 };

    [TestCase(3, 0)]
    [TestCase(4, 400)]
    [TestCase(7, 400)]
    [TestCase(8, 800)]
    [TestCase(12, 1200)]
    public void EveryFourthBakeIsFree(int quantity, long off) =>
        Promotions.Price(BuyThreeGetOne, Cart((1, 400, quantity))).DiscountCents.Should().Be(off);

    [Test]
    public void TheCheapestOnesInTheWholeCartAreFree()
    {
        CartSummary mixed = Cart((1, 700, 2), (2, 350, 1), (3, 500, 1));
        Promotions.Price(BuyThreeGetOne, mixed).DiscountCents.Should().Be(350);

        // Two free: both from the cheaper end, even when they are different bakes.
        CartSummary eight = Cart((1, 700, 6), (2, 350, 1), (3, 500, 1));
        Promotions.Price(BuyThreeGetOne, eight).DiscountCents.Should().Be(850);
    }

    [Test]
    public void ExtrasAtALowerPriceAreTheCheapestOnes()
    {
        // 2 at $5 and 2 more at $4: the free one is a $4 one, so nobody gets back more than they pay.
        CartSummary cart = Cart(new CartLine(1, "Roll", null, 500, 4, ExplicitLineTotalCents: 1800, RollingStartQuantity: 2, RollingAdditionalPriceCents: 400));
        cart.TotalCents.Should().Be(1800);
        cart.Lines[0].UnitPrices().Should().Equal(500, 500, 400, 400);
        Promotions.Price(BuyThreeGetOne, cart).DiscountCents.Should().Be(400);
    }

    [Test]
    public void LimitsOnBakesAndFreeOnesCount()
    {
        PromoCode promo = BuyThreeGetOne;
        promo.BakeIds = [2];
        Promotions.Price(promo, Cart((1, 300, 8), (2, 600, 3))).Applies.Should().BeFalse();
        Promotions.Price(promo, Cart((1, 300, 8), (2, 600, 4))).DiscountCents.Should().Be(600);

        promo.BakeIds = [];
        promo.MaxFree = 1;
        Promotions.Price(promo, Cart((1, 300, 12))).DiscountCents.Should().Be(300);
    }

    [TestCase(2, "Add 2 more and the cheapest one is free.")]
    [TestCase(3, "Add 1 more and the cheapest one is free.")]
    [TestCase(4, null)]
    [TestCase(7, "Add 1 more and you get another one free.")]
    public void ItSaysWhatIsMissing(int quantity, string? hint) =>
        Promotions.Price(BuyThreeGetOne, Cart((1, 400, quantity))).Hint.Should().Be(hint);

    [Test]
    public void AGiftFromTheMenuIsOneFreeOfWhatIsInTheCart()
    {
        var gift = new PromoCode { Code = "G", GiftProductId = 2, GiftName = "Orange Roll", MinimumCents = 1000 };
        Promotions.Price(gift, Cart((1, 500, 2))).Hint.Should().Be("Add Orange Roll to your cart and you get one free.");
        Promotions.Price(gift, Cart((1, 500, 2), (2, 600, 2))).DiscountCents.Should().Be(600);

        // The gift itself doesn't count toward what they have to spend.
        PromoOffer tooSmall = Promotions.Price(gift, Cart((1, 500, 1), (2, 600, 1)));
        tooSmall.Applies.Should().BeFalse();
        tooSmall.Hint.Should().Contain("$5.00 more");
    }

    [Test]
    public void AGiftThatIsNotOnTheMenuTakesNothingOff()
    {
        PromoOffer offer = Promotions.Price(new PromoCode { Code = "G", GiftName = "Sticker", GiftCostCents = 50 }, Cart((1, 500, 1)));
        offer.Should().Match<PromoOffer>(o => o.Applies && o.Gift == "Sticker" && o.DiscountCents == 0 && o.ValueCents == 50);
    }

    [TestCase(1, 400)]
    [TestCase(9, 400)]
    public void AFreeBakeIsOneOnly(int quantity, long off) =>
        Promotions.Price(new PromoCode { Code = "F", FreeQuantity = 1 }, Cart((1, 400, quantity), (2, 900, 1))).DiscountCents.Should().Be(off);

    [Test]
    public void AnOrderTooSmallForACardIsFree()
    {
        CartSummary cart = Cart((1, 500, 1));
        Promotions.Price(new PromoCode { Code = "A", AmountOffCents = 480 }, cart).DiscountCents.Should().Be(500);
        Promotions.Price(new PromoCode { Code = "A", AmountOffCents = 450 }, cart).DiscountCents.Should().Be(450);
        Promotions.Price(new PromoCode { Code = "A", AmountOffCents = 9000 }, cart).DiscountCents.Should().Be(500);
        Promotions.Price(new PromoCode { Code = "A", PercentOff = 100 }, cart).DiscountCents.Should().Be(500);
    }
}
