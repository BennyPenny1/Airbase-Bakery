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

                                            Airbase Bakery is that kitchen, opened up to my community. Every roll is mixed, rolled and swirled by hand in small batches, and baked fresh for the day you collect it.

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
        "Fresh-baked cinnamon rolls made to order — order online for local pickup";

    [StringLength(1000)]
    public string? PickupInstructions { get; set; }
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