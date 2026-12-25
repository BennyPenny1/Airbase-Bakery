using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Models;

/// <summary>How the loyalty program works. There is one row, made the first time the owner saves it.</summary>
public class LoyaltyProgram
{
    public int Id { get; set; }
    public bool IsOn { get; set; }

    /// <summary>When it was first turned on. Orders paid before that don't count by themselves.</summary>
    public DateTimeOffset? StartedAt { get; set; }

    [MaxLength(60)]
    public string Name { get; set; } = "Crumb Club";

    /// <summary>What one point is called, and more than one.</summary>
    [MaxLength(30)]
    public string PointName { get; set; } = "crumb";

    [MaxLength(30)]
    public string PointsName { get; set; } = "crumbs";

    public int PointsPerDollar { get; set; } = 10;

    /// <summary>Extra points with someone's first order. Zero for none.</summary>
    public int FirstOrderPoints { get; set; }

    /// <summary>Points go when someone hasn't ordered for this long. Null means never.</summary>
    public int? ExpireAfterMonths { get; set; }

    public bool CountCustomOrders { get; set; } = true;

    /// <summary>How much of what people spend the owner wants to give back, which the reward calculator aims for.</summary>
    [Precision(5, 2)]
    public decimal GiveBackPercent { get; set; } = 8;

    /// <summary>"1 crumb" or "120 crumbs".</summary>
    public string Points(int count) => $"{count.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} {(count == 1 ? PointName : PointsName)}";

    public int PointsFor(long cents) => (int)Math.Clamp(cents * PointsPerDollar / 100, 0, int.MaxValue);
}

/// <summary>Something customers can get for points. Taking one makes a promo code only they can use, once.</summary>
public class LoyaltyReward : OfferRules
{
    public int Id { get; set; }
    public int Points { get; set; }
    public bool IsActive { get; set; } = true;

    /// <summary>How long they have to use it. Null means as long as they like.</summary>
    public int? GoodForDays { get; set; }

    /// <summary>How often one customer can get it. Null means any number of times.</summary>
    public int? MaxPerCustomer { get; set; }
}

/// <summary>Points someone got or spent. Their balance is what these add up to.</summary>
public class LoyaltyEntry
{
    public int Id { get; set; }

    [MaxLength(450)]
    public string UserId { get; set; } = string.Empty;

    /// <summary>Below zero when they were spent or taken away.</summary>
    public int Points { get; set; }

    /// <summary>Says once what this is for, such as "order:12", so the same thing can never count twice.</summary>
    [MaxLength(120)]
    public string? Key { get; set; }

    public int? OrderId { get; set; }

    /// <summary>Points per dollar when the order was paid, so a refund later takes away the right number.</summary>
    public int? Rate { get; set; }

    [MaxLength(200)]
    public string Note { get; set; } = string.Empty;

    public DateTimeOffset At { get; set; }

    /// <summary>Points for an order can be spent from its pickup day, when it can't be cancelled any more.</summary>
    public DateOnly SpendableOn { get; set; }
}
