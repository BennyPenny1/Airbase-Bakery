using System.Collections.Frozen;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>
/// One seasonal decoration. <paramref name="Name"/> completes the switch's label ("Turn off snow"),
/// <paramref name="Motion"/> is a <c>season-effect--*</c> style in season-effects.css, <paramref name="Count"/> is how
/// many pieces a wide screen shows, and <paramref name="Shapes"/> are SVG contents drawn on a 24 by 24 grid.
/// The first shape is also the switch's icon.
/// </summary>
public sealed record SeasonEffect(string Name, string Motion, int Count, params string[] Shapes);

/// <summary>Every seasonal decoration, by season key. To add or change one, edit only this table.</summary>
public static class SeasonEffects
{
    private const string Fall = "fall";
    private const string Twinkle = "twinkle";
    private const string Burst = "burst";
    private const string Still = "still";

    private const string Star =
        """<path d="M12 2.5l2.9 6.2 6.8.8-5 4.6 1.3 6.7-6-3.3-6 3.3 1.3-6.7-5-4.6 6.8-.8Z"/>""";

    private const string Petal = """<path d="M12 3c6 5 6 12 0 18-6-6-6-13 0-18Z"/><path d="M12 9v7"/>""";

    private const string Leaf =
        """<path d="M12 2c5 4 7 9 5 13.5-1.5 3-5 3.5-5 3.5s-3.5-.5-5-3.5C5 11 7 6 12 2Z"/><path d="M12 7v15M12 12l3-2.5M12 15.5l-3-2.5"/>""";

    private const string Dot = """<circle cx="12" cy="12" r="6"/>""";

    private static readonly FrozenDictionary<string, SeasonEffect> ByKey = new Dictionary<string, SeasonEffect>
    {
        ["new-years"] = new(
            "confetti", Fall, 14,
            """<path d="M4 5l4-1.5 2 6-4 1.5ZM16 4l5 6-7 1ZM8 15l5 1-1 6-5-1Z"/><circle cx="18.5" cy="17.5" r="2.5"/>""",
            """<path d="M12 5l7 13H5Z"/>""",
            Dot),
        ["valentines"] = new(
            "hearts", Fall, 11,
            """<path d="M12 20S4 14.8 4 9.2a4.2 4.2 0 0 1 8-1.8 4.2 4.2 0 0 1 8 1.8C20 14.8 12 20 12 20Z"/>"""),
        ["st-patricks"] = new(
            "clovers", Fall, 11,
            """<path d="M12 12q0 6 3 10"/><circle cx="12" cy="7" r="4"/><circle cx="7.5" cy="13" r="4"/><circle cx="16.5" cy="13" r="4"/>"""),
        ["easter"] = new("petals", Fall, 12, Petal),
        ["mothers-day"] = new("petals", Fall, 12, Petal),
        ["memorial-day"] = new(
            "poppy", Still, 1,
            """
            <path d="M12 12q1 6-1 11"/><circle cx="12" cy="6.5" r="4.5"/><circle cx="7.5" cy="11" r="4.5"/>
            <circle cx="16.5" cy="11" r="4.5"/><circle class="season-solid" cx="12" cy="10.5" r="2.2"/>
            """),
        ["independence-day"] = new(
            "fireworks", Burst, 4,
            WithBacking("M12 1.5v6M12 16.5v6M1.5 12h6M16.5 12h6M4.6 4.6l4.2 4.2M15.2 15.2l4.2 4.2M19.4 4.6l-4.2 4.2M8.8 15.2l-4.2 4.2")),
        ["labor-day"] = new(
            "wheat", Fall, 9,
            """
            <path d="M12 23V6"/><path d="M12 7c-2-2-2-4 0-6 2 2 2 4 0 6Z"/>
            <path d="M12 12c-3 0-4.5-1.5-4.5-4.5 3 0 4.5 1.5 4.5 4.5ZM12 12c3 0 4.5-1.5 4.5-4.5-3 0-4.5 1.5-4.5 4.5Z"/>
            <path d="M12 17.5c-3 0-4.5-1.5-4.5-4.5 3 0 4.5 1.5 4.5 4.5ZM12 17.5c3 0 4.5-1.5 4.5-4.5-3 0-4.5 1.5-4.5 4.5Z"/>
            """),
        ["halloween"] = new(
            "bats and leaves", Fall, 9,
            """<path d="M12 8.5l-1.5-3L10 8C8 6.3 5 5 1.5 5c2 2.5 2.5 5 2 8 2-1.2 4-.8 5 1 1.6-.2 2.8 1.5 3.5 4.5.7-3 1.9-4.7 3.5-4.5 1-1.8 3-2.2 5-1-.5-3 0-5.5 2-8C19 5 16 6.3 14 8l-.5-2.5Z"/>""",
            Leaf),
        ["veterans-day"] = new("stars", Twinkle, 7, Star),
        ["thanksgiving"] = new("autumn leaves", Fall, 11, Leaf),
        ["christmas"] = new("snow", Fall, 18, WithBacking("M12 3v18M4.2 7.5l15.6 9M19.8 7.5l-15.6 9"), Dot, Dot)
    }.ToFrozenDictionary();

    public static IEnumerable<string> Keys => ByKey.Keys;

    /// <summary>The season's decoration, or null when the key is unknown.</summary>
    public static SeasonEffect? Find(string? key) => key is null ? null : ByKey.GetValueOrDefault(key);

    /// <summary>Open lines have no fill, so a paper-colored line behind them keeps them visible on dark grounds.</summary>
    private static string WithBacking(string path) =>
        $"""<path class="season-backing" d="{path}"/><path d="{path}"/>""";
}
