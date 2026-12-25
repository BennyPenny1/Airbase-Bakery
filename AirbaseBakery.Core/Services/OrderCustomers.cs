using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Services;

public sealed record OrderCustomer(string? Name, string? Email)
{
    public static readonly OrderCustomer Unknown = new(null, null);

    /// <summary>What to call them on a list or a box.</summary>
    public string Label => Name ?? Email ?? "Account unavailable";
}

/// <summary>
/// Finds who placed each order, all in one go. Guests have no account, so theirs comes from the order, or from the request for a custom order.
/// </summary>
public sealed class OrderCustomers(StoreDbContext db)
{
    public async Task<Dictionary<int, OrderCustomer>> FindAsync(
        IReadOnlyCollection<Order> orders, CancellationToken cancellationToken = default)
    {
        List<string> accountIds = orders.Select(o => o.CustomerId).Where(id => id.Length > 0).Distinct().ToList();
        List<int> requestIds = orders.Select(o => o.CustomRequestId).OfType<int>().Distinct().ToList();
        Dictionary<string, string?> emails = await db.Users.AsNoTracking()
            .Where(u => accountIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.Email, cancellationToken);
        Dictionary<string, string> names = await db.CustomerProfiles.AsNoTracking()
            .Where(p => accountIds.Contains(p.UserId))
            .ToDictionaryAsync(p => p.UserId, p => p.FullName, cancellationToken);
        Dictionary<int, OrderCustomer> guests = await db.CustomRequests.AsNoTracking()
            .Where(r => requestIds.Contains(r.Id))
            .ToDictionaryAsync(r => r.Id, r => new OrderCustomer(r.Name, r.Email), cancellationToken);

        return orders.ToDictionary(o => o.Id, o =>
        {
            OrderCustomer guest = o.CustomRequestId is { } id ? guests.GetValueOrDefault(id, OrderCustomer.Unknown) : new OrderCustomer(o.GuestName, o.GuestEmail);
            string? name = names.GetValueOrDefault(o.CustomerId);
            return new OrderCustomer(
                string.IsNullOrWhiteSpace(name) ? guest.Name : name,
                emails.GetValueOrDefault(o.CustomerId) ?? guest.Email);
        });
    }
}
