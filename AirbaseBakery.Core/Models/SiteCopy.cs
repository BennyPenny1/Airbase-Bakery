using System.ComponentModel.DataAnnotations;

namespace AirbaseBakery.Core.Models;

public sealed class SiteCopy
{
    public const int SettingsId = 1;

    public int Id { get; set; } = SettingsId;

    [Required]
    [StringLength(160)]
    public string HomeAboutHeading { get; set; } = "A little bit about me and my bakery.";

    [Required]
    [StringLength(4000)]
    public string HomeAboutBody { get; set; } = """
                                                Being a military spouse has meant living in unfamiliar places, sometimes in countries I never expected to call home. But baking for me has been a real joy for me shared around the table can make somewhere new feel a little more familiar.

                                                Airbase Bakery grew from that kitchen table. Every roll is made by hand, with faith, gratitude and the same care I bake for my own family.
                                                """;

    [Required]
    [StringLength(160)]
    public string AboutHeading { get; set; } = "Welcome to Airbase Bakery";

    [Required]
    [StringLength(600)]
    public string AboutIntro { get; set; } =
        "A home bakery inspired by military family life, faith, and the joy of gathering around something freshly baked.";

    [Required]
    [StringLength(6000)]
    public string AboutBody { get; set; } = """
                                            Military life means packing up, moving on and starting over, often far from family. Through every posting, the kitchen has been where a new house becomes a home: cinnamon rolls on a Saturday morning, a batch for the new neighbors, a tray for the squadron get-together.

                                            Airbase Bakery is that kitchen, opened up to my community. Every roll is mixed, rolled, and swirled by hand from scratch for your pickup.

                                            I am grateful for every order. Thank you for supporting a military family's small business.
                                            """;

    [StringLength(600)]
    public string? AboutVerse { get; set; } = "Taste and see that the Lord is good.";

    [StringLength(100)]
    public string? AboutVerseReference { get; set; } = "Psalm 34:8";

    [Required]
    [StringLength(600)]
    public string FooterAbout { get; set; } =
        "A home bakery run by a military spouse and mom, sharing warm cinnamon rolls with my community, wherever the service takes me.";

    [StringLength(600)]
    public string? FooterVerse { get; set; } = "Taste and see that the Lord is good.";

    [StringLength(100)]
    public string? FooterVerseReference { get; set; } = "Psalm 34:8";

    [StringLength(240)]
    public string? AnnouncementBar { get; set; } =
        "Homemade cinnamon rolls made to order — order online for local pickup";

    [StringLength(1000)]
    public string? PickupInstructions { get; set; }

    // Expanded storefront copy (nullable; blank values fall back to built-in defaults).
    [StringLength(120)]
    public string? HeroKickerTop { get; set; }

    [StringLength(160)]
    public string? HeroHeading { get; set; }

    [StringLength(120)]
    public string? HeroKickerBottom { get; set; }

    [StringLength(600)]
    public string? HeroDescription { get; set; }

    [StringLength(600)]
    public string? MenuIntro { get; set; }

    [StringLength(120)]
    public string? OrderingHeading { get; set; }

    [StringLength(600)]
    public string? OrderingIntro { get; set; }

    [StringLength(120)]
    public string? Step1Title { get; set; }

    [StringLength(400)]
    public string? Step1Body { get; set; }

    [StringLength(120)]
    public string? Step2Title { get; set; }

    [StringLength(400)]
    public string? Step2Body { get; set; }

    [StringLength(120)]
    public string? Step3Title { get; set; }

    [StringLength(400)]
    public string? Step3Body { get; set; }

    [StringLength(120)]
    public string? Step4Title { get; set; }

    [StringLength(400)]
    public string? Step4Body { get; set; }

    [StringLength(120)]
    public string? DropAlertsHeading { get; set; }

    [StringLength(600)]
    public string? DropAlertsBody { get; set; }

    [StringLength(160)]
    public string? CatalogHeading { get; set; }

    [StringLength(600)]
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

    [StringLength(120)]
    public string? AboutKickerTop { get; set; }

    [StringLength(120)]
    public string? AboutKickerBottom { get; set; }

    [StringLength(120)]
    public string? Owner1Name { get; set; }

    [StringLength(120)]
    public string? Owner1Title { get; set; }

    [StringLength(1000)]
    public string? Owner1Bio { get; set; }

    [StringLength(120)]
    public string? Owner2Name { get; set; }

    [StringLength(120)]
    public string? Owner2Title { get; set; }

    [StringLength(1000)]
    public string? Owner2Bio { get; set; }

    public string EffectiveHeroKickerTop => OrDefault(HeroKickerTop, "Homemade to order");
    public string EffectiveHeroHeading => OrDefault(HeroHeading, "Fresh from the hangar");
    public string EffectiveHeroKickerBottom => OrDefault(HeroKickerBottom, "Homemade cinnamon rolls");
    public string EffectiveHeroDescription => OrDefault(HeroDescription, "Soft, generously swirled homemade cinnamon rolls prepared for scheduled pickup dates. Reserve from the lineup online and collect during your pickup window.");
    public string EffectiveMenuIntro => OrDefault(MenuIntro, "Every roll is homemade from scratch. Reserve from the active pickup lineup or browse our full catalog.");
    public string EffectiveOrderingHeading => OrDefault(OrderingHeading, "How pickup works");
    public string EffectiveOrderingIntro => OrDefault(OrderingIntro, "Reserve your homemade rolls from an open pickup date before the cutoff, save your confirmation, and collect during your pickup window.");
    public string EffectiveStep1Title => OrDefault(Step1Title, "Pick a pickup date");
    public string EffectiveStep1Body => OrDefault(Step1Body, "Choose an open pickup date from the schedule to view that date's flavor lineup.");
    public string EffectiveStep2Title => OrDefault(Step2Title, "Reserve your rolls");
    public string EffectiveStep2Body => OrDefault(Step2Body, "Choose your flavors from the lineup and complete secure online checkout.");
    public string EffectiveStep3Title => OrDefault(Step3Title, "Save & show your confirmation");
    public string EffectiveStep3Body => OrDefault(Step3Body, "Save your emailed order confirmation or pull it up in My Orders to show as proof of purchase at pickup.");
    public string EffectiveStep4Title => OrDefault(Step4Title, "Enjoy");
    public string EffectiveStep4Body => OrDefault(Step4Body, "Bring your box home and enjoy with family, friends, or the whole squadron.");
    public string EffectiveDropAlertsHeading => OrDefault(DropAlertsHeading, "Never miss a pickup");
    public string EffectiveDropAlertsBody => OrDefault(DropAlertsBody, "Subscribers get an email the moment a new pickup date and lineup open for ordering. Unsubscribe in one click anytime.");
    public string EffectiveCatalogHeading => OrDefault(CatalogHeading, "Order cinnamon rolls");
    public string EffectiveCatalogSubtitle => OrDefault(CatalogSubtitle, "Homemade from scratch for scheduled pickup dates. Pick a date below to reserve from the lineup.");
    public string EffectiveAboutKickerTop => OrDefault(AboutKickerTop, "The people behind the rolls");
    public string EffectiveAboutKickerBottom => OrDefault(AboutKickerBottom, "Homemade from scratch");
    public string EffectiveOwner1Name => OrDefault(Owner1Name, "Carmen Raines");
    public string EffectiveOwner1Title => OrDefault(Owner1Title, "The Baker");
    public string EffectiveOwner1Bio => OrDefault(Owner1Bio, "Mixes, rolls, and glazes every cinnamon roll by hand from scratch. Each pickup lineup is tested, refined, and baked with care for our community.");
    public string EffectiveOwner2Name => OrDefault(Owner2Name, "Jason Raines");
    public string EffectiveOwner2Title => OrDefault(Owner2Title, "Chief Financial Officer (CFO)");
    public string EffectiveOwner2Bio => OrDefault(Owner2Bio, "Keeps the books balanced, ingredient supply organized, and pickup days running smoothly behind the scenes so Carmen can stay focused on baking.");

    private static string OrDefault(string? value, string fallback) =>
        string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
}

public sealed class Testimonial
{
    public int Id { get; set; }

    [Required]
    [StringLength(1000)]
    public string Quote { get; set; } = string.Empty;

    [StringLength(120)]
    public string? Attribution { get; set; }
}