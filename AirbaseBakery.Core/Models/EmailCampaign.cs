using System.ComponentModel.DataAnnotations;

namespace AirbaseBakery.Core.Models;

public static class CampaignStatuses
{
    public const string Draft = "Draft";
    public const string Sent = "Sent";
    public const string PartialFailure = "PartialFailure";
    public const string Failed = "Failed";

    /// <summary>Its pickup date was deleted before it reached everyone, so nobody else should get it.</summary>
    public const string Stopped = "Stopped";
}

/// <summary>A broadcast email sent by the owner (pickup drop announcement or bakery update).</summary>
public static class CampaignAudiences
{
    public const string Subscribers = "Subscribers";
    public const string PaidCustomers = "PaidCustomers";

    /// <summary>Everyone who signed up or has an account, except people who unsubscribed. For season messages.</summary>
    public const string Everyone = "Everyone";

    /// <summary>The ones the owner can write to from the studio.</summary>
    public static readonly IReadOnlyList<string> All = [Subscribers, PaidCustomers,];
}

public class EmailCampaign
{
    public int Id { get; set; }
    public int? PickupDayId { get; set; }
    public PickupDay? PickupDay { get; set; }

    /// <summary>Later dates that opened together with <see cref="PickupDay"/>, which it is about too.</summary>
    public List<DateOnly> MoreDates { get; set; } = [];

    [Required]
    [MaxLength(200)]
    public string Subject { get; set; } = string.Empty;

    [MaxLength(200)]
    public string? Headline { get; set; }

    [MaxLength(5000)]
    public string MessageBody { get; set; } = string.Empty;

    /// <summary>Who it was sent to: one of <see cref="CampaignAudiences"/>.</summary>
    [Required]
    [MaxLength(32)]
    public string Audience { get; set; } = CampaignAudiences.Subscribers;

    /// <summary>The <see cref="Seasons"/> key of a season's message, whose drawing is across the top.</summary>
    [MaxLength(40)]
    public string? SeasonKey { get; set; }

    /// <summary>The code in it, if any.</summary>
    [MaxLength(40)]
    public string? PromoCode { get; set; }

    [MaxLength(64)]
    public string? HeroImagePath { get; set; }

    [MaxLength(100)]
    public string? CtaLabel { get; set; }

    public bool IncludeMenu { get; set; } = true;
    public bool IncludePickupInfo { get; set; } = true;
    public int RecipientCount { get; set; }
    public int SentCount { get; set; }
    public int FailedCount { get; set; }

    /// <summary>How many people got it as a notification on their phone. Null when it was only emailed.</summary>
    public int? PhoneCount { get; set; }

    [Required]
    [MaxLength(32)]
    public string Status { get; set; } = CampaignStatuses.Draft;

    [MaxLength(1000)]
    public string? ErrorSummary { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? SentAt { get; set; }

    /// <summary>Who already got it, so the rest can be emailed later without anyone getting it twice.</summary>
    public List<EmailCampaignDelivery> Deliveries { get; set; } = [];
}

/// <summary>One address an <see cref="EmailCampaign"/> reached.</summary>
public class EmailCampaignDelivery
{
    public int Id { get; set; }
    public int EmailCampaignId { get; set; }

    [Required]
    [MaxLength(254)]
    public string Email { get; set; } = string.Empty;
}

/// <summary>The message customers get when a season starts, as the owner set it up.</summary>
public class SeasonMessage
{
    /// <summary>One of the <see cref="Seasons"/>.</summary>
    [Key]
    [MaxLength(40)]
    public string SeasonKey { get; set; } = string.Empty;

    public bool IsOn { get; set; }

    /// <summary>Null while it is the built-in one.</summary>
    [MaxLength(200)]
    public string? Subject { get; set; }

    [MaxLength(4000)]
    public string? Body { get; set; }

    /// <summary>The first day of the run it last went out for, so each run gets it once.</summary>
    public DateOnly? SentForRun { get; set; }
}
