using System.Globalization;
using System.Text;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>The swirl of a cinnamon roll as one line from the middle out, which fills up as someone earns points.</summary>
public static class RollSpiral
{
    /// <summary>For a 200 by 200 picture.</summary>
    public static readonly string Path = Draw();

    private static string Draw()
    {
        const double turns = 4.25, start = 6, end = 88;
        const int steps = 240;
        var path = new StringBuilder();
        for (int i = 0; i <= steps; i++)
        {
            double part = (double)i / steps, angle = part * turns * 2 * Math.PI, radius = start + (end - start) * part;
            path.Append(i == 0 ? 'M' : 'L').Append(string.Create(
                CultureInfo.InvariantCulture, $"{100 + radius * Math.Cos(angle):0.#} {100 + radius * Math.Sin(angle):0.#}"));
        }

        return path.ToString();
    }
}
