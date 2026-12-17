/// <summary>
/// Ad frequency rules (GDD 2.1/2.2), measured on the monotonic clock:
/// interstitial not in the first 3 min of a session, at least 5 min apart, not within 60 s after a rewarded ad
/// (nor while one is on screen); Time Warp rewarded at most once per 10 min.
/// IC-ADS-01: the 3-minute grace also restarts when the app comes back from the background.
/// </summary>
public sealed class AdPacing
{
    public double InterstitialCooldown = 300;
    public double SessionGrace = 180;
    public double AfterRewardedGrace = 60;
    public double TimeWarpCooldown = 600;

    readonly IClock clock;
    readonly double sessionStart;
    double graceAnchor;
    double lastInterstitial = double.NegativeInfinity;
    double lastRewarded = double.NegativeInfinity;
    double lastTimeWarp = double.NegativeInfinity;

    public AdPacing(IClock clock)
    {
        this.clock = clock;
        sessionStart = graceAnchor = clock.Realtime;
    }

    /// <summary>True while a rewarded ad is on screen (set by AdManager).</summary>
    public bool RewardedShowing { get; set; }

    public bool InterstitialAllowed
    {
        get
        {
            double t = clock.Realtime;
            return !RewardedShowing
                && t - graceAnchor >= SessionGrace
                && t - lastInterstitial >= InterstitialCooldown
                && t - lastRewarded >= AfterRewardedGrace;
        }
    }

    /// <summary>Seconds since launch or since the app last came back to the foreground.</summary>
    public double SinceGraceStart => clock.Realtime - graceAnchor;
    public double InterstitialCooldownLeft => System.Math.Max(0, InterstitialCooldown - (clock.Realtime - lastInterstitial));
    /// <summary>Seconds since the last interstitial, or since launch if none was shown yet.</summary>
    public double SinceLastInterstitial => clock.Realtime - (double.IsNegativeInfinity(lastInterstitial) ? sessionStart : lastInterstitial);

    public bool TimeWarpOffCooldown => clock.Realtime - lastTimeWarp >= TimeWarpCooldown;
    public double TimeWarpCooldownLeft => System.Math.Max(0, TimeWarpCooldown - (clock.Realtime - lastTimeWarp));

    public void MarkInterstitialShown() => lastInterstitial = clock.Realtime;
    public void MarkRewardedClosed() { lastRewarded = clock.Realtime; RewardedShowing = false; }
    public void MarkTimeWarpGranted() => lastTimeWarp = clock.Realtime;
    /// <summary>App returned from the background: no interstitial for another SessionGrace seconds.</summary>
    public void MarkForeground() => graceAnchor = clock.Realtime;
}
