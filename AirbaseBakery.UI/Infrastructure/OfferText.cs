using AirbaseBakery.Core.Models;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>Says in plain words what a promo's rules are.</summary>
public static class OfferText
{
    /// <summary>The main promo as the banner says it, such as "Get 15% off Orange Roll".</summary>
    /// <param name="withSeason">Also name its season, where nothing around it does.</param>
    public static string Headline(PromoCode promo, IReadOnlyCollection<Product> bakes, bool withSeason = true)
    {
        string offer = promo.OfferFor(bakes);
        string said = promo.Kind switch
        {
            PromoKinds.BuyGet => offer,
            PromoKinds.Gift => $"Get a free {offer["Free ".Length..]}",
            _ => $"Get {char.ToLowerInvariant(offer[0])}{offer[1..]}"
        };
        return withSeason && promo.Season is { } season ? $"{said} for {season.Name}" : said;
    }

    /// <summary>What the headline leaves out.</summary>
    public static string FinePrint(PromoCode promo, IReadOnlyCollection<Product> bakes)
    {
        List<string> only = bakes.Where(b => promo.BakeIds.Contains(b.Id)).Select(b => b.Name).ToList();
        string?[] parts =
        [
            promo.Kind == PromoKinds.BuyGet ? $"The cheapest {(promo.FreeQuantity is > 1 ? "ones are" : "one is")} free{(promo.MaxFree is { } most ? $", up to {most} per order" : null)}." : null,
            promo.Kind != PromoKinds.Gift && only.Count > 3 ? $"Works on {string.Join(", ", only)}." : null,
            promo.MoreSteps.Count > 0 ? $"Spend {OfferRules.Dollars(promo.Steps.First().SpendCents)} or more." : null,
            promo is { Kind: PromoKinds.Gift, GiftProductId: not null } ? "Add it to your cart to get it free." : null,
            promo.OncePerCustomer ? "Once per customer." : null,
            promo.ExpiresOn is { } last ? $"Until {Format.LongDate(last)}." : null
        ];
        return string.Join(" ", parts.Where(p => p is not null));
    }

    /// <param name="bakes">The menu, to name the bakes a promo is limited to.</param>
    /// <param name="today">Null to leave its first and last day out.</param>
    /// <param name="withOffer">Also say what the offer is, when it has a name of its own.</param>
    public static string Terms(PromoCode promo, IReadOnlyCollection<Product> bakes, DateOnly? today, bool withOffer = true)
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

        if (today is not null && promo.ExpiresOn is { } last)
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
            parts.Add($"{(!withOffer || promo.Title is null ? string.Empty : promo.Offer + ". ")}The cheapest one you order for a pickup date.");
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
