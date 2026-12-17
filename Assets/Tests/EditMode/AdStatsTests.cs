using NUnit.Framework;

/// IC-ADS-01 D3: per-day counters.
public class AdStatsTests
{
    [Test]
    public void CountsPerFormatAndErrorCodeAndRoundTrips()
    {
        var s = new AdStats("2026-12-17");
        s.Record("rewarded", "request", null, "2026-12-17");
        s.Record("rewarded", "failed", 3, "2026-12-17");
        s.Record("rewarded", "failed", 3, "2026-12-17");
        s.Record("rewarded", "failed", 2, "2026-12-17");
        s.Record("rewarded", "show", null, "2026-12-17");     // not counted
        s.Record("interstitial", "shown", null, "2026-12-17");
        var back = AdStats.Parse(s.Serialize());
        Assert.AreEqual(1, back.Get("rewarded", "request"));
        Assert.AreEqual(2, back.Get("rewarded", "failed.3"));
        Assert.AreEqual(3, back.FailedTotal("rewarded"));
        Assert.AreEqual(1, back.Get("interstitial", "shown"));
        Assert.AreEqual(0, back.Get("rewarded", "show"));
        StringAssert.Contains("failed.3=2", back.Summary());
    }

    [Test]
    public void NewDayStartsFresh()
    {
        var s = new AdStats("2026-12-17");
        s.Record("rewarded", "request", null, "2026-12-17");
        s.Record("rewarded", "request", null, "2026-12-18");
        Assert.AreEqual("2026-12-18", s.Day);
        Assert.AreEqual(1, s.Get("rewarded", "request"));
    }

    [Test]
    public void BadDataNeverThrows()
    {
        Assert.AreEqual(0, AdStats.Parse(null).Get("rewarded", "request"));
        Assert.AreEqual(0, AdStats.Parse("garbage").Get("rewarded", "request"));
        Assert.AreEqual(0, AdStats.Parse("2026|rewarded:request=x,=4").Get("rewarded", "request"));
    }
}
