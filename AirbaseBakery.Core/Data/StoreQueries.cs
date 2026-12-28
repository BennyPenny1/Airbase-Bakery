using AirbaseBakery.Core.Models;

namespace AirbaseBakery.Core.Data;

/// <summary>Questions many pages ask of the same tables, so they all get the same answer.</summary>
public static class StoreQueries
{
    /// <summary>Paid, and not picked up yet. <see cref="Order.IsToHandOver"/> is the same for one that is loaded.</summary>
    public static IQueryable<Order> ToHandOver(this IQueryable<Order> orders) =>
        orders.Where(o => o.PaymentStatus == PaymentStatuses.Paid && FulfillmentStatuses.Open.Contains(o.FulfillmentStatus));

    /// <summary>What customers can see in the catalog and ask for. A pickup date can sell more than these.</summary>
    public static IQueryable<Product> InShop(this IQueryable<Product> bakes) =>
        bakes.Where(p => p.IsAvailable && p.ImagePath != null && p.PriceCents > 0);

    /// <summary>The order the owner put them in, then by name.</summary>
    public static IOrderedQueryable<Product> InMenuOrder(this IQueryable<Product> bakes) =>
        bakes.OrderBy(p => p.DisplayOrder ?? int.MaxValue).ThenBy(p => p.Name).ThenBy(p => p.Id);
}
