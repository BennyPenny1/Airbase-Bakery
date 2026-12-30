using System.ComponentModel.DataAnnotations.Schema;
using System.ComponentModel.DataAnnotations;

namespace AirbaseBakery.Core.Models;

public class PromoCode : OfferRules
{
    public int Id { get; set; }

    /// <summary>Optional bigger steps for dollars off. An order gets the highest one it reaches, and never more than one.</summary>
    public List<PromoStep> MoreSteps { get; set; } = [];

    /// <summary>Every step of dollars off, smallest first.</summary>
    [NotMapped]
    public IEnumerable<PromoStep> Steps => MoreSteps.Prepend(new PromoStep(MinimumCents ?? 0, AmountOffCents ?? 0)).OrderBy(s => s.SpendCents);

    [NotMapped]
    public override string Offer => MoreSteps.Count > 0 ? $"Up to {Dollars(Steps.Max(s => s.OffCents))} off" : base.Offer;

    [NotMapped]
    public override string OfferInFull => MoreSteps.Count > 0 ? Offer : base.OfferInFull;

    [Required]
    [MaxLength(40)]
    public string Code { get; set; } = string.Empty;

    public DateOnly? ExpiresOn { get; set; }
    public int? MaxUses { get; set; }
    public int TimesUsed { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>When true, only users listed in <see cref="Recipients"/> may redeem this promo code.</summary>
    public bool IsRestrictedToRecipients { get; set; }

    public List<PromoCodeRecipient> Recipients { get; set; } = [];

    /// <summary>The email that announced it, kept so it can still go to people it didn't reach.</summary>
    [MaxLength(EmailLimits.Subject)]
    public string? EmailSubject { get; set; }

    /// <summary>The big heading. Null is the usual one.</summary>
    [MaxLength(EmailLimits.Headline)]
    public string? EmailHeadline { get; set; }

    [MaxLength(EmailLimits.Body)]
    public string? EmailBody { get; set; }

    /// <summary>What it says at the bottom, under its button.</summary>
    [MaxLength(EmailLimits.Ending)]
    public string? EmailEnding { get; set; }

    /// <summary>What it says as a phone notification, when the owner wrote that herself. Null is the offer in short.</summary>
    [MaxLength(PhoneNoticeLimits.Title)]
    public string? PhoneTitle { get; set; }

    [MaxLength(PhoneNoticeLimits.Text)]
    public string? PhoneText { get; set; }

    /// <summary>Whether it is also shown on phones, and not only emailed.</summary>
    public bool AlsoPhones { get; set; } = true;

    public int EmailsUnsent { get; set; }

    /// <summary>When the last batch started, while the email is going out. Old means it was cut short.</summary>
    public DateTimeOffset? EmailSendingAt { get; set; }
    public List<PromoEmailDelivery> EmailDeliveries { get; set; } = [];

    /// <summary>The first day it works. Null means right away.</summary>
    public DateOnly? StartsOn { get; set; }

    /// <summary>
    /// Key of the <see cref="Seasons"/> it was made for, or null. Its first and last day are that season's next run, so it
    /// doesn't come back by itself a year later.
    /// </summary>
    [MaxLength(40)]
    public string? SeasonKey { get; set; }

    [NotMapped]
    public Season? Season => Seasons.Find(SeasonKey);

    /// <summary>The main promo: the banner shows it with its code. Never two on the same day.</summary>
    public bool IsAnnounced { get; set; }

    /// <summary>The day its email goes out by itself, or null when there is none waiting.</summary>
    public DateOnly? EmailOn { get; set; }

    public bool OncePerCustomer { get; set; }

    /// <summary>The loyalty reward this came from, or null for a promo the owner made.</summary>
    public int? RewardId { get; set; }

    /// <summary>What they paid for it in points.</summary>
    public int? RewardPoints { get; set; }
}

/// <summary>Someone who already got the email about a promo code.</summary>
public class PromoEmailDelivery
{
    public int Id { get; set; }
    public int PromoCodeId { get; set; }

    [Required]
    [MaxLength(256)]
    public string Email { get; set; } = string.Empty;
}

/// <summary>An allowed recipient for a targeted <see cref="PromoCode"/>.</summary>
public class PromoCodeRecipient
{
    public int Id { get; set; }
    public int PromoCodeId { get; set; }
    public PromoCode PromoCode { get; set; } = null!;

    [MaxLength(450)]
    public string? UserId { get; set; }

    [Required]
    [MaxLength(256)]
    public string Email { get; set; } = string.Empty;

    [MaxLength(120)]
    public string? CustomerName { get; set; }
}
