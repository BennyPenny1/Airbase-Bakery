using AirbaseBakery.Core.Models;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>Says in plain words what a promo's rules are.</summary>
public static class OfferText
{
    /// <param name="bakes">The menu, to name the bakes a promo is limited to.</param>
    /// <param name="withOffer">Also say what the offer is, when it has a name of its own.</param>
    public static string Terms(PromoCode promo, IReadOnlyCollection<Product> bakes, DateOnly today, bool withOffer = true)
    {
        var parts = Rules(promo, bakes, withOffer);
        if (promo.OncePerCustomer)
        {
            parts.Add("Once per customer.");
        }

        if (promo.StartsOn > today)
        {
            parts.Add($"Starts {Format.LongDate(promo.StartsOn.Value)}.");
        }

        if (promo.ExpiresOn is { } last)
        {
            parts.Add($"Until {Format.LongDate(last)}.");
        }

        return string.Join(" ", parts);
    }

    public static string Terms(OfferRules offer, IReadOnlyCollection<Product> bakes) => string.Join(" ", Rules(offer, bakes, withOffer: true));

    private static List<string> Rules(OfferRules promo, IReadOnlyCollection<Product> bakes, bool withOffer)
    {
        var parts = new List<string>();
        if (promo.Kind == PromoKinds.BuyGet)
        {
            parts.Add($"{(!withOffer || promo.Title is null ? string.Empty : promo.Offer + ". ")}The cheapest {(promo.FreeQuantity is > 1 ? "ones are" : "one is")} free.");
        }
        else if (promo.Kind == PromoKinds.FreeBake)
        {
            parts.Add($"{(!withOffer || promo.Title is null ? string.Empty : promo.Offer + ". ")}The cheapest in the cart.");
        }
        else if (withOffer && promo.Title is not null)
        {
            parts.Add($"{promo.OfferInFull}.");
        }

        List<string> only = bakes.Where(b => promo.BakeIds.Contains(b.Id)).Select(b => b.Name).ToList();
        if (promo.Kind != PromoKinds.Gift && only.Count > 0)
        {
            parts.Add($"On {string.Join(", ", only)}.");
        }

        if (promo is PromoCode { MoreSteps.Count: > 0 } stepped)
        {
            // Customers see "up to" its biggest step, and the cart says how far the next one is.
            parts.AddRange(withOffer ? [] : stepped.Steps.Select(s => s.InWords));
            return parts;
        }

        bool isSaid = promo.Kind == PromoKinds.Amount && withOffer && promo.Title is not null;
        if (promo.MinimumCents is { } minimum && !isSaid)
        {
            parts.Add($"{(promo.Kind == PromoKinds.Amount ? "When you spend" : "Spend")} {OfferRules.Dollars(minimum)} or more.");
        }

        if (promo.MaxFree is { } most)
        {
            parts.Add($"Up to {most} free per order.");
        }

        return parts;
    }
}
