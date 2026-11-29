using AirbaseBakery.Core.Services;

namespace AirbaseBakery.Tests;

public class CalendarFeedTests
{
    [Category("Unit")]
    [Category("Calendar")]
    [Test]
    public void LongIcsLinesAreFoldedAt75Octets()
    {
        string folded = CalendarFeed.Fold("SUMMARY:" + new string('a', 200));
        folded.Split("\r\n").Should().OnlyContain(line => System.Text.Encoding.UTF8.GetByteCount(line) <= 75);
        folded.Replace("\r\n ", string.Empty).Should().Be("SUMMARY:" + new string('a', 200));
    }
}