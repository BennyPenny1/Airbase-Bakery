using AirbaseBakery.Core.Services;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>Says what the reward calculator found.</summary>
public static class RewardWords
{
    public static string Verdict(RewardVerdict verdict) => verdict switch
    {
        RewardVerdict.LosesMoney => "You'd lose money on this",
        RewardVerdict.Generous => "More than you aim for",
        RewardVerdict.OnTarget => "About right",
        RewardVerdict.Stingy => "Takes too long to earn",
        _ => "Not enough to go on"
    };

    public static string Orders(decimal orders) =>
        orders < 0.75m ? "less than one usual order" : Math.Round(orders) is var whole && whole <= 1 ? "about one usual order" : $"about {whole:0} usual orders";

    /// <summary>How much of the meter is filled. What the owner aims for is always the middle.</summary>
    public static int OnMeter(decimal backPercent, decimal aim) => aim <= 0 ? 0 : (int)Math.Clamp(backPercent / aim * 50, 1, 100);
}
