using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace AirbaseBakery.UI.Infrastructure;

public class QuoteOrderInput
{
    public int RequestId { get; set; }
    public DateOnly? ApprovedPickupDate { get; set; }
    public string? StartTime { get; set; } = "10:00";
    public string? EndTime { get; set; } = "12:00";

    [StringLength(200)]
    public string? Location { get; set; }

    [StringLength(1000)]
    public string? Instructions { get; set; }
    public string? OwnerResponse { get; set; }
    public decimal? ServiceFee { get; set; }
    public DateOnly? PaymentCutoffDate { get; set; }
    public List<QuoteLineInput> Lines { get; set; } = [];
}

public class QuoteLineInput
{
    public int? ProductId { get; set; }

    /// <summary>What it is, when it's a one-time item that isn't a bake. A bake always comes from the catalog.</summary>
    public string? NotABake { get; set; }
    public int? Quantity { get; set; }
    public decimal? UnitPrice { get; set; }
}

/// <summary>The bakes, price, pickup and pay-by day, for <c>_QuoteFields</c>.</summary>
/// <param name="Id">Keeps the boxes' ids apart.</param>
/// <param name="MessageTo">Who the optional message is for. Null leaves the box out.</param>
public sealed record QuoteFields(QuoteOrderInput Input, IReadOnlyList<Product> Products, int Id, string? MessageTo = null)
{
    /// <summary>Always leaves spare rows, however many bakes the customer asked for.</summary>
    public int RowCount => Math.Max(QuoteForm.MaxRows, Input.Lines.Count(l => l.ProductId.HasValue || !string.IsNullOrWhiteSpace(l.NotABake)) + 2);
}

/// <summary>
/// Putting a price on something for one customer: a request being approved, or a private pickup the owner makes herself.
/// She decides, so the smallest orders, set sizes and days that customers have to follow don't count here.
/// </summary>
public sealed class QuoteForm(StoreDbContext db, StoreCalendar calendar, TimeProvider clock)
{
    public const int MaxRows = 5;
    public const int MaxLines = 50;

    /// <summary>The day, hours and place they pick up, and by when they have to pay.</summary>
    public async Task CheckPickupAsync(QuoteOrderInput input, ModelStateDictionary problems, CancellationToken cancellationToken)
    {
        if (input.ApprovedPickupDate is null)
        {
            problems.AddModelError("QuoteInput.ApprovedPickupDate", "Choose an approved pickup date.");
        }

        if (PickupHours.EndTooSoon(input.StartTime, input.EndTime))
        {
            problems.AddModelError("QuoteInput.EndTime", PickupHours.EndsTooSoon);
        }

        // On one of the bakery's own dates the place is already known.
        (string? place, string? instructions) = (input.Location.TrimToNull(), input.Instructions.TrimToNull());
        if ((place is null || instructions is null) && input.ApprovedPickupDate is { } day)
        {
            bool isPickupDate = await db.PickupDays.AnyAsync(d => d.Date == day, cancellationToken);
            if (place is null && !isPickupDate)
            {
                problems.AddModelError("QuoteInput.Location", $"{Format.LongDate(day)} isn't one of your pickup dates, so say where they pick up.");
            }

            if (instructions is null && (place is not null || !isPickupDate))
            {
                problems.AddModelError("QuoteInput.Instructions", "Tell them how to pick up.");
            }
        }

        if (place?.Length > 200)
        {
            problems.AddModelError("QuoteInput.Location", "Keep the place under 200 characters.");
        }

        if (instructions?.Length > 1000)
        {
            problems.AddModelError("QuoteInput.Instructions", "Keep the instructions under 1,000 characters.");
        }

        // Every quote needs a cutoff, otherwise an unpaid request would never cancel itself.
        if (input.PaymentCutoffDate is null && input.ApprovedPickupDate is { } approvedDate)
        {
            input.PaymentCutoffDate = DefaultPaymentCutoff(approvedDate);
        }

        if (input.PaymentCutoffDate is { } payCutoff)
        {
            if (payCutoff < calendar.Today)
            {
                problems.AddModelError("QuoteInput.PaymentCutoffDate", "Pay by can't be in the past.");
            }
            else if (input.ApprovedPickupDate is { } pickupDt && payCutoff > pickupDt)
            {
                problems.AddModelError("QuoteInput.PaymentCutoffDate", "Pay by has to be on or before the pickup date.");
            }
        }
    }

    /// <summary>What goes on the order: the bakes, anything else, and the service fee.</summary>
    public async Task<List<OrderItem>> ReadItemsAsync(QuoteOrderInput input, ModelStateDictionary problems, CancellationToken cancellationToken)
    {
        List<QuoteLineInput> rawLines = (input.Lines ?? [])
            .Take(MaxLines)
            .Where(l => l.ProductId.HasValue || l.NotABake.TrimToNull() is not null || l.Quantity.HasValue || l.UnitPrice.HasValue)
            .ToList();

        if (rawLines.Count == 0)
        {
            problems.AddModelError("QuoteInput.Lines", "Choose at least one bake.");
        }

        var requestedProductIds = rawLines
            .Where(l => l.ProductId.HasValue)
            .Select(l => l.ProductId!.Value)
            .Distinct()
            .ToList();

        Dictionary<int, Product> catalogLookup = await db.Products.AsNoTracking()
            .Where(p => requestedProductIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, cancellationToken);

        var items = new List<OrderItem>();
        for (int idx = 0; idx < rawLines.Count; idx++)
        {
            QuoteLineInput line = rawLines[idx];
            int rowNum = idx + 1;

            string? notABake = line.ProductId.HasValue ? null : line.NotABake.TrimToNull();
            Product? product = line.ProductId is { } productId ? catalogLookup.GetValueOrDefault(productId) : null;
            if (product is null && notABake is null)
            {
                problems.AddModelError("QuoteInput.Lines", $"Item {rowNum}: choose a bake. Add a new one to your catalog first, or press \"Add something else\" and say what it is.");
                continue;
            }

            if (notABake?.Length > 200)
            {
                problems.AddModelError("QuoteInput.Lines", $"Item {rowNum}: keep what it is to 200 characters or fewer.");
                continue;
            }

            string itemName = product?.Name ?? notABake!;

            if (line.Quantity is null or < 1 or > 500)
            {
                problems.AddModelError("QuoteInput.Lines", $"{itemName}: enter how many, from 1 to 500.");
                continue;
            }

            decimal effectivePrice = line.UnitPrice ?? (product?.PriceCents ?? 0) / 100m;
            if (!BakePrice.IsValid(effectivePrice))
            {
                problems.AddModelError("QuoteInput.Lines", $"{itemName}: enter a price {BakePrice.Limits}.");
                continue;
            }

            int unitPriceCents = Format.Cents(effectivePrice);
            int qty = line.Quantity.Value;
            items.Add(new OrderItem
            {
                ProductId = product?.Id,
                ProductName = itemName,
                Quantity = qty,
                UnitPriceCents = unitPriceCents,
                LineTotalCents = (long)unitPriceCents * qty,
                UnitCostCents = product?.UnitCostCents,
                IsFee = product is null
            });
        }

        if (input.ServiceFee is { } rawFee && rawFee != 0m)
        {
            if (rawFee < 0m || rawFee > 10000m)
            {
                problems.AddModelError("QuoteInput.ServiceFee", "Service fee must be between $0 and $10,000.");
            }
            else
            {
                int cents = Format.Cents(rawFee);
                items.Add(new OrderItem
                {
                    ProductId = null,
                    ProductName = OrderItem.ServiceFeeName,
                    Quantity = 1,
                    UnitPriceCents = cents,
                    LineTotalCents = cents,
                    UnitCostCents = null,
                    IsFee = true
                });
            }
        }

        if (items.Sum(i => i.GetLineTotalCents()) < Promotions.SmallestChargeCents && problems.IsValid)
        {
            problems.AddModelError("QuoteInput.Lines", $"Total order amount must be at least {Format.Money(Promotions.SmallestChargeCents)}.");
        }

        return items;
    }

    /// <summary>Makes the order they can pay, and moves the request on to waiting for payment.</summary>
    /// <returns>The order, or null when the request was already answered.</returns>
    public async Task<Order?> ApproveAsync(
        CustomRequest req, QuoteOrderInput input, List<OrderItem> items, CancellationToken cancellationToken)
    {
        DateTimeOffset now = clock.GetUtcNow();
        Order order = OrderFor(req, input, items, now);
        order.CustomRequestId = req.Id;
        Fill(req, input, items);
        req.Status = CustomRequestStatuses.Quoted;
        req.Order = order;
        req.QuotedAt = now;
        req.QuoteToken ??= NewToken(); // one the owner makes comes with its own; a new price for an old request has none left
        req.HandledAt = now;
        if (!await SaveAsync(req, cancellationToken))
        {
            return null;
        }

        db.ChangeTracker.AcceptAllChanges();
        return order;
    }

    public static string NewToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();

    public static Order OrderFor(CustomRequest req, QuoteOrderInput input, List<OrderItem> items, DateTimeOffset now) => new()
    {
        CustomerId = !string.IsNullOrWhiteSpace(req.CustomerId) ? req.CustomerId : Order.GuestPrefix + req.Email.Trim().ToLowerInvariant(),
        PickupDate = input.ApprovedPickupDate!.Value,
        CreatedAt = now,
        PaymentStatus = PaymentStatuses.Pending,
        FulfillmentStatus = FulfillmentStatuses.Pending,
        IsCustomOrder = true,
        CustomerNotes = RequestWords.ForOrder(req.Description.TrimToNull()),
        Items = items
    };

    /// <summary>When, where and how they pick up, and by when they pay.</summary>
    public static void Fill(CustomRequest req, QuoteOrderInput input, List<OrderItem> items)
    {
        req.ApprovedPickupDate = input.ApprovedPickupDate!.Value;
        req.ApprovedPickupWindow = PickupHours.Between(input.StartTime, input.EndTime);
        req.ApprovedPickupLocation = input.Location.TrimToNull();
        req.ApprovedPickupInstructions = input.Instructions.TrimToNull();
        req.ServiceFeeCents = items.Find(i => i.ProductName == OrderItem.ServiceFeeName && i.IsFee)?.UnitPriceCents;
        req.PaymentCutoffDate = input.PaymentCutoffDate;
        req.OwnerResponse = input.OwnerResponse.TrimToNull();
    }

    /// <summary>The form as it was last sent for this request, or null when it never was.</summary>
    public async Task<QuoteOrderInput?> PreviousAsync(CustomRequest req, IReadOnlyDictionary<int, Product> products, CancellationToken cancellationToken)
    {
        Order? previous = await db.Orders.AsNoTracking().Include(o => o.Items)
            .Where(o => o.CustomRequestId == req.Id)
            .OrderByDescending(o => o.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (previous is null)
        {
            return null;
        }

        (string start, string end) = PickupHours.Parse(req.ApprovedPickupWindow);
        return new QuoteOrderInput
        {
            RequestId = req.Id,
            ApprovedPickupDate = previous.PickupDate,
            StartTime = start,
            EndTime = end,
            Location = req.ApprovedPickupLocation,
            Instructions = req.ApprovedPickupInstructions,
            OwnerResponse = req.OwnerResponse,
            ServiceFee = req.ServiceFeeCents is > 0 and var fee ? fee / 100m : null,
            PaymentCutoffDate = req.PaymentCutoffDate >= calendar.Today ? req.PaymentCutoffDate : DefaultPaymentCutoff(previous.PickupDate),
            Lines = previous.Items
                .Where(i => i.ProductId is { } id ? products.ContainsKey(id) : i.IsFee && i.ProductName != OrderItem.ServiceFeeName)
                .Select(i => new QuoteLineInput { ProductId = i.ProductId, NotABake = i.ProductId is null ? i.ProductName : null, Quantity = i.Quantity, UnitPrice = i.UnitPriceCents / 100m })
                .ToList()
        };
    }

    /// <summary>The day the form starts with when nobody asked for one: a week from today.</summary>
    public DateOnly SuggestedPickup => calendar.Today.AddDays(7);

    /// <summary>Three days to pay, but no later than two days before pickup.</summary>
    public DateOnly DefaultPaymentCutoff(DateOnly pickup)
    {
        DateOnly today = calendar.Today;
        DateOnly beforePickup = pickup.AddDays(-2);
        DateOnly threeDays = today.AddDays(3);
        DateOnly cutoff = beforePickup < threeDays ? beforePickup : threeDays;
        return cutoff < today ? today : cutoff;
    }

    /// <summary>The order and the request are saved together, and only once however often the button is pressed.</summary>
    private Task<bool> SaveAsync(CustomRequest req, CancellationToken cancellationToken) =>
        db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            if (await db.CustomRequests.Where(r => r.Id == req.Id && r.Status == CustomRequestStatuses.New)
                    .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, CustomRequestStatuses.Quoted), cancellationToken) == 0)
            {
                return false;
            }

            await db.SaveChangesAsync(false, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return true;
        });

    public static string? Clip(string? text, int length) => text?.Length > length ? text[..length] : text;
}
