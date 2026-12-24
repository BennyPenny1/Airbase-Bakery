using System.Collections.Frozen;
using System.Text.Json;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>What moves behind the homepage hero during a season. Drawn by season-scene.js.</summary>
/// <param name="Name">Completes the switch's label: "Turn off snow".</param>
/// <param name="Motion">One of the <c>motions</c> in season-scene.js.</param>
/// <param name="Amount">How many pieces, where 1 is that motion's usual number.</param>
/// <param name="Speed">How fast, where 1 is that motion's usual pace.</param>
/// <param name="Shapes">SVG path data, centered on 0,0 and about 24 wide. Some motions draw their own shapes.</param>
public sealed record SeasonEffect(string Name, string Motion, double Amount = 1, double Speed = 1, params string[] Shapes)
{
    /// <summary>Draw every piece in the accent color, instead of mixing in the paper color.</summary>
    public bool OneColor { get; init; }

    public string ToJson() => JsonSerializer.Serialize(this, JsonSerializerOptions.Web);
}

/// <summary>
/// Every season's movement, by season key. Each season also has a border drawn in <c>wwwroot/img/seasons/{key}.svg</c>.
/// </summary>
public static class SeasonEffects
{
    private const string Petal = "M0-11C7-6 8 4 0 11C-8 4-7-6 0-11Z";
    private const string Heart = "M0 10C-15 1-11-11-4-10C-1.6-9.6 0-7.6 0-5.6C0-7.6 1.6-9.6 4-10C11-11 15 1 0 10Z";
    private const string OakLeaf =
        "M0 13L0 9C-3 9-7 8-6.5 4.5C-10 4.5-10 0-6.5-.5C-9.5-3-8-7-4.5-6C-4.5-10-2-13 0-13C2-13 4.5-10 4.5-6C8-7 9.5-3 6.5-.5C10 0 10 4.5 6.5 4.5C7 8 3 9 0 9Z";
    private const string MapleLeaf =
        "M0 13L.5 6L6.5 7.5L5.5 4.5L11 0L8.5-1.5L9.5-6L5.5-5L4.5-7L2.5-4.5L3-10.5L1.5-9.5L0-13L-1.5-9.5L-3-10.5L-2.5-4.5L-4.5-7L-5.5-5L-9.5-6L-8.5-1.5L-11 0L-5.5 4.5L-6.5 7.5L-.5 6Z";
    private const string Clover =
        "M-.6 2C-7 9-12 3-8.5 0C-12-3-7-9-.6-2C-1-4-3.5-5-4-8C-4-12 0-11 0-9C0-11 4-12 4-8C3.5-5 1-4 .6-2C7-9 12-3 8.5 0C12 3 7 9 .6 2C.8 6 2 9 4 11L2.5 12C.5 9-.4 6-.6 2Z";

    private static readonly FrozenDictionary<string, SeasonEffect> ByKey = new Dictionary<string, SeasonEffect>
    {
        ["new-years"] = new("confetti", "tumble", 1.6, 1.25, "M-3-9H3V9H-3Z", "M-6-6H6V6H-6Z", "M0-7L7 6H-7Z"),
        ["valentines"] = new("hearts", "rise", Shapes: Heart),
        ["st-patricks"] = new("clovers", "tumble", Shapes: Clover),
        ["easter"] = new("petals", "tumble", 1.2, 0.9, Petal),
        ["mothers-day"] = new("petals", "tumble", 1.2, 0.8, Petal, Heart),
        // A few poppy petals, falling slowly, as at a remembrance service.
        ["memorial-day"] = new("poppy petals", "tumble", 0.45, 0.6, "M0 10C-12 8-13-6-5-9C-2-10 2-10 5-9C13-6 12 8 0 10Z") { OneColor = true },
        ["independence-day"] = new("fireworks", "fireworks"),
        ["labor-day"] = new("gears", "gears"),
        ["halloween"] = new("bats", "flight"),
        ["veterans-day"] = new("stars", "twinkle"),
        ["thanksgiving"] = new("autumn leaves", "tumble", Shapes: [OakLeaf, MapleLeaf]),
        ["christmas"] = new("snow", "snow")
    }.ToFrozenDictionary();

    public static IEnumerable<string> Keys => ByKey.Keys;

    /// <summary>The season's movement, or null when the key is unknown.</summary>
    public static SeasonEffect? Find(string? key) => key is null ? null : ByKey.GetValueOrDefault(key);
}
