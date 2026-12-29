using System.ComponentModel.DataAnnotations;

namespace AirbaseBakery.Core.Models;

/// <summary>
/// The owner's storefront text and photos. To add editable text, add a property with [StringLength] and [Display]
/// (plus [DefaultText] when blank should fall back to built-in text); see <see cref="SiteCopyField"/>.
/// </summary>
public sealed class SiteCopy
{
    public const int SettingsId = 1;

    public int Id { get; set; } = SettingsId;

    [Required]
    [StringLength(160)]
    [Display(Name = "About Me heading")]
    public string HomeAboutHeading { get; set; } = "A little bit about me and my bakery.";

    [Required]
    [StringLength(4000)]
    [Display(Name = "About Me preview")]
    [DataType(DataType.MultilineText)]
    public string HomeAboutBody { get; set; } = """
                                                Being a military spouse has meant living in unfamiliar places, sometimes in countries I never expected to call home. But baking for me has been a real joy for me shared around the table can make somewhere new feel a little more familiar.

                                                Airbase Bakery grew from that kitchen table. Every roll is made by hand, with faith, gratitude and the same care I bake for my own family.
                                                """;

    [StringLength(12)]
    [Display(Name = "About Me stamp word")]
    [DefaultText("Home")]
    public string? HomeAboutStampWord { get; set; }

    [StringLength(30)]
    [Display(Name = "About Me stamp top")]
    [DefaultText("Homemade cinnamon rolls")]
    public string? HomeAboutStampTop { get; set; }

    [StringLength(30)]
    [Display(Name = "About Me stamp bottom")]
    [DefaultText("local pickup")]
    public string? HomeAboutStampBottom { get; set; }

    [Required]
    [StringLength(160)]
    [Display(Name = "Page heading")]
    public string AboutHeading { get; set; } = "Welcome to Airbase Bakery";

    [Required]
    [StringLength(600)]
    [Display(Name = "Introduction")]
    [DataType(DataType.MultilineText)]
    public string AboutIntro { get; set; } =
        "A home bakery inspired by military family life, faith, and the joy of gathering around something freshly baked.";

    [Required]
    [StringLength(6000)]
    [Display(Name = "Story")]
    [DataType(DataType.MultilineText)]
    public string AboutBody { get; set; } = """
                                            Military life means packing up, moving on and starting over, often far from family. Through every posting, the kitchen has been where a new house becomes a home: cinnamon rolls on a Saturday morning, a batch for the new neighbors, a tray for the squadron get-together.

                                            Airbase Bakery is that kitchen, opened up to my community. Every roll is mixed, rolled, and swirled by hand from scratch for your pickup.

                                            I am grateful for every order. Thank you for supporting a military family's small business.
                                            """;

    [StringLength(600)]
    [Display(Name = "About Us verse")]
    [DataType(DataType.MultilineText)]
    public string? AboutVerse { get; set; } = "Taste and see that the Lord is good.";

    [StringLength(100)]
    [Display(Name = "About Us verse reference")]
    public string? AboutVerseReference { get; set; } = "Psalm 34:8";

    [Required]
    [StringLength(600)]
    [Display(Name = "Footer description")]
    [DataType(DataType.MultilineText)]
    public string FooterAbout { get; set; } =
        "A home bakery run by a military spouse and mom, sharing warm cinnamon rolls with my community, wherever the service takes me.";

    [StringLength(600)]
    [Display(Name = "Footer verse")]
    [DataType(DataType.MultilineText)]
    public string? FooterVerse { get; set; } = "Taste and see that the Lord is good.";

    [StringLength(100)]
    [Display(Name = "Footer verse reference")]
    public string? FooterVerseReference { get; set; } = "Psalm 34:8";

    [StringLength(240)]
    [Display(Name = "Top announcement bar")]
    public string? AnnouncementBar { get; set; } =
        "Homemade cinnamon rolls made to order — order online for local pickup";

    /// <summary>Shown under the bakery's name in every email.</summary>
    [StringLength(120)]
    [Display(Name = "Tagline")]
    [DefaultText("Faith · Family · Homemade cinnamon rolls")]
    public string? Tagline { get; set; }

    [StringLength(1000)]
    [Display(Name = "Pickup instructions")]
    [DataType(DataType.MultilineText)]
    public string? PickupInstructions { get; set; }

    [StringLength(120)]
    [Display(Name = "Small line above the heading")]
    [DefaultText("Homemade to order")]
    public string? HeroKickerTop { get; set; }

    [StringLength(160)]
    [Display(Name = "Main heading")]
    [DefaultText("Fresh from the hangar")]
    public string? HeroHeading { get; set; }

    [StringLength(120)]
    [Display(Name = "Small line below the heading")]
    [DefaultText("Homemade cinnamon rolls")]
    public string? HeroKickerBottom { get; set; }

    [StringLength(600)]
    [Display(Name = "Text below the heading")]
    [DataType(DataType.MultilineText)]
    [DefaultText("Soft, generously swirled homemade cinnamon rolls prepared for scheduled pickup dates. Reserve from the lineup online and collect during your pickup window.")]
    public string? HeroDescription { get; set; }

    [StringLength(600)]
    [Display(Name = "Next pickup lineup intro")]
    [DataType(DataType.MultilineText)]
    [DefaultText("Every bake is homemade from scratch. Reserve from the active pickup lineup or browse our full catalog.")]
    public string? MenuIntro { get; set; }

    [StringLength(120)]
    [Display(Name = "Ordering section heading")]
    [DefaultText("How pickup works")]
    public string? OrderingHeading { get; set; }

    [StringLength(600)]
    [Display(Name = "Ordering section intro")]
    [DataType(DataType.MultilineText)]
    [DefaultText("Reserve your homemade bakes from an open pickup date before the cutoff, save your confirmation, and collect during your pickup window.")]
    public string? OrderingIntro { get; set; }

    [StringLength(120)]
    [Display(Name = "Step 1 title")]
    [DefaultText("Pick your date and bakes")]
    public string? Step1Title { get; set; }

    [StringLength(400)]
    [Display(Name = "Step 1 description")]
    [DataType(DataType.MultilineText)]
    [DefaultText("Choose an open pickup date, then your bakes from that date's lineup.")]
    public string? Step1Body { get; set; }

    [StringLength(12)]
    [Display(Name = "Step 1 stamp word")]
    [DefaultText("Pick")]
    public string? Step1StampWord { get; set; }

    [StringLength(30)]
    [Display(Name = "Step 1 stamp top")]
    [DefaultText("Choose your date")]
    public string? Step1StampTop { get; set; }

    [StringLength(30)]
    [Display(Name = "Step 1 stamp bottom")]
    [DefaultText("choose your bakes")]
    public string? Step1StampBottom { get; set; }

    [StringLength(120)]
    [Display(Name = "Step 2 title")]
    [DefaultText("Pay to reserve")]
    public string? Step2Title { get; set; }

    [StringLength(400)]
    [Display(Name = "Step 2 description")]
    [DataType(DataType.MultilineText)]
    [DefaultText("Check out securely online to reserve your bakes for that date.")]
    public string? Step2Body { get; set; }

    [StringLength(12)]
    [Display(Name = "Step 2 stamp word")]
    [DefaultText("Pay")]
    public string? Step2StampWord { get; set; }

    [StringLength(30)]
    [Display(Name = "Step 2 stamp top")]
    [DefaultText("Reserve online")]
    public string? Step2StampTop { get; set; }

    [StringLength(30)]
    [Display(Name = "Step 2 stamp bottom")]
    [DefaultText("secure checkout")]
    public string? Step2StampBottom { get; set; }

    [StringLength(120)]
    [Display(Name = "Step 3 title")]
    [DefaultText("Pull up with your confirmation")]
    public string? Step3Title { get; set; }

    [StringLength(400)]
    [Display(Name = "Step 3 description")]
    [DataType(DataType.MultilineText)]
    [DefaultText("Come during your pickup window and show your emailed confirmation, or open it in My Orders.")]
    public string? Step3Body { get; set; }

    [StringLength(12)]
    [Display(Name = "Step 3 stamp word")]
    [DefaultText("Pull up")]
    public string? Step3StampWord { get; set; }

    [StringLength(30)]
    [Display(Name = "Step 3 stamp top")]
    [DefaultText("Bring your confirmation")]
    public string? Step3StampTop { get; set; }

    [StringLength(30)]
    [Display(Name = "Step 3 stamp bottom")]
    [DefaultText("local pickup")]
    public string? Step3StampBottom { get; set; }

    [StringLength(120)]
    [Display(Name = "Step 4 title")]
    [DefaultText("Dig in")]
    public string? Step4Title { get; set; }

    [StringLength(400)]
    [Display(Name = "Step 4 description")]
    [DataType(DataType.MultilineText)]
    [DefaultText("Bring your box home and enjoy with family, friends, or the whole squadron.")]
    public string? Step4Body { get; set; }

    [StringLength(12)]
    [Display(Name = "Step 4 stamp word")]
    [DefaultText("Dig in")]
    public string? Step4StampWord { get; set; }

    [StringLength(30)]
    [Display(Name = "Step 4 stamp top")]
    [DefaultText("Homemade glaze")]
    public string? Step4StampTop { get; set; }

    [StringLength(30)]
    [Display(Name = "Step 4 stamp bottom")]
    [DefaultText("ready to share")]
    public string? Step4StampBottom { get; set; }

    [StringLength(120)]
    [Display(Name = "Pickup alerts heading")]
    [DefaultText("Never miss a pickup")]
    public string? DropAlertsHeading { get; set; }

    [StringLength(600)]
    [Display(Name = "Pickup alerts body")]
    [DataType(DataType.MultilineText)]
    [DefaultText("I'll let you know when I'm baking next.")]
    public string? DropAlertsBody { get; set; }

    [StringLength(12)]
    [Display(Name = "Pickup alerts stamp word")]
    [DefaultText("Pickup")]
    public string? DropAlertsStampWord { get; set; }

    [StringLength(30)]
    [Display(Name = "Pickup alerts stamp top")]
    [DefaultText("New pickup dates")]
    public string? DropAlertsStampTop { get; set; }

    [StringLength(30)]
    [Display(Name = "Pickup alerts stamp bottom")]
    [DefaultText("homemade rolls")]
    public string? DropAlertsStampBottom { get; set; }

    [StringLength(160)]
    [Display(Name = "Order page heading")]
    [DefaultText("Order cinnamon rolls")]
    public string? CatalogHeading { get; set; }

    [StringLength(600)]
    [Display(Name = "Order page subtitle")]
    [DataType(DataType.MultilineText)]
    [DefaultText("Homemade from scratch for scheduled pickup dates. Pick a date below to reserve from the lineup.")]
    public string? CatalogSubtitle { get; set; }

    // Customizable homepage photo overrides (null = automatic fallback to product photos).
    [MaxLength(64)]
    public string? HeroPhotoPath { get; set; }

    [MaxLength(64)]
    public string? DropAlertsPhotoPath { get; set; }

    [MaxLength(64)]
    public string? AboutPhotoPath { get; set; }

    [MaxLength(64)]
    public string? AboutPagePhotoPath { get; set; }

    [MaxLength(64)]
    public string? Owner1PhotoPath { get; set; }

    [MaxLength(64)]
    public string? Owner2PhotoPath { get; set; }

    /// <summary>Every spot on the site for a photo of the owner's own. Anything about all of them goes through this list.</summary>
    public static readonly IReadOnlyList<SitePhotoSpot> PhotoSpots =
    [
        new("hero", "Hero", c => c.HeroPhotoPath, (c, path) => c.HeroPhotoPath = path),
        new("drop", "Drop", c => c.DropAlertsPhotoPath, (c, path) => c.DropAlertsPhotoPath = path),
        new("about", "About", c => c.AboutPhotoPath, (c, path) => c.AboutPhotoPath = path),
        new("aboutpage", "AboutPage", c => c.AboutPagePhotoPath, (c, path) => c.AboutPagePhotoPath = path),
        new("owner1", "Owner1", c => c.Owner1PhotoPath, (c, path) => c.Owner1PhotoPath = path),
        new("owner2", "Owner2", c => c.Owner2PhotoPath, (c, path) => c.Owner2PhotoPath = path)
    ];

    public bool Shows(string photo) => PhotoSpots.Any(s => s.Get(this) == photo);

    [StringLength(120)]
    [Display(Name = "Small line above the About heading")]
    [DefaultText("The people behind the rolls")]
    public string? AboutKickerTop { get; set; }

    [StringLength(120)]
    [Display(Name = "Small line below the About heading")]
    [DefaultText("Homemade from scratch")]
    public string? AboutKickerBottom { get; set; }

    [StringLength(120)]
    [Display(Name = "Person 1 name")]
    [DefaultText("Carmen Raines")]
    public string? Owner1Name { get; set; }

    [StringLength(120)]
    [Display(Name = "Person 1 title")]
    [DefaultText("The Baker")]
    public string? Owner1Title { get; set; }

    [StringLength(1000)]
    [Display(Name = "Person 1 description")]
    [DataType(DataType.MultilineText)]
    [DefaultText("Crafts every single roll from scratch. From flour to finished roll. Basically, I make what you eat.")]
    public string? Owner1Bio { get; set; }

    [StringLength(120)]
    [Display(Name = "Person 2 name")]
    [DefaultText("Jason Raines")]
    public string? Owner2Name { get; set; }

    [StringLength(120)]
    [Display(Name = "Person 2 title")]
    [DefaultText("Chief Financial Officer (CFO)")]
    public string? Owner2Title { get; set; }

    [StringLength(1000)]
    [Display(Name = "Person 2 description")]
    [DataType(DataType.MultilineText)]
    [DefaultText("The one worrying about the taxes and whatnot. BORING. He flies planes, which is cool too, I guess.")]
    public string? Owner2Bio { get; set; }
}

/// <param name="Key">Its name in addresses and scripts.</param>
/// <param name="Field">Its name in the form on Content &amp; photos.</param>
public sealed record SitePhotoSpot(string Key, string Field, Func<SiteCopy, string?> Get, Action<SiteCopy, string?> Set);

public sealed class Testimonial
{
    public int Id { get; set; }

    [Required]
    [StringLength(1000)]
    public string Quote { get; set; } = string.Empty;

    [StringLength(120)]
    public string? Attribution { get; set; }

    /// <summary>The picked-up order a customer wrote this about. Null when the owner typed it in.</summary>
    public int? OrderId { get; set; }

    /// <summary>Only approved ones are on the site. A customer's waits for the owner.</summary>
    public bool IsApproved { get; set; } = true;
}