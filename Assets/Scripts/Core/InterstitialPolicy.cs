public enum InterstitialTrigger { DialogClosed, Milestone, BuyBreak }

public enum InterstitialDecision { None, Wait, Show, Dropped }

/// <summary>
/// IC-ADS-01: when to load and when to show the interstitial. Pure logic on top of AdPacing; AdManager asks it
/// once per tick. Times are monotonic seconds.
///
/// Load (lazy): only when the session (since launch / return from background) is at least 150 s old AND the
/// interstitial cooldown has at most 30 s left, so a loaded ad is almost always shown.
///
/// Show (natural breaks only, never on app open/return, never right after a tap):
///   DialogClosed - player closed Stats, How to Play or the Prestige result: 0.5 s later.
///   Milestone    - a building reached a multiple of 25: 1 s later.
///   BuyBreak     - a purchase at least 8 min after the last interstitial: 0.5 s after the tap.
/// An opportunity waits for the player's fingers: no pointer down, and 0.5 s since a single tap or 2 s since the
/// last of a burst of taps (two taps less than 2 s apart). It is dropped if a hard rule blocks it (pacing, ads
/// blocked, a dialog/tutorial on screen, no ready ad) or if it cannot be used within 5 s of its due time.
/// </summary>
public sealed class InterstitialPolicy
{
    public const double LoadLead = 30;
    public const double BuyBreakInterval = 8 * 60;
    public const double DialogDelay = 0.5, MilestoneDelay = 1.0, BuyDelay = 0.5;
    public const double SingleTapQuiet = 0.5, BurstQuiet = 2.0, BurstWindow = 2.0;
    public const double OfferLifetime = 5;

    readonly AdPacing pacing;
    double lastTap = double.NegativeInfinity;
    bool burst;
    bool pending;
    double dueAt;

    public InterstitialTrigger PendingTrigger { get; private set; }
    public bool HasPending => pending;
    public string LastDropReason { get; private set; }

    public InterstitialPolicy(AdPacing pacing) => this.pacing = pacing;

    /// <summary>Load only when the ad is about to be usable (session >= 150 s and cooldown left <= 30 s).</summary>
    public bool ShouldLoad(bool slotCanLoad, bool adsBlocked) =>
        slotCanLoad && !adsBlocked
        && pacing.SinceGraceStart >= pacing.SessionGrace - LoadLead
        && pacing.InterstitialCooldownLeft <= LoadLead;

    /// <summary>Any tap on the game (coin or buy button).</summary>
    public void OnTap(double now)
    {
        burst = now - lastTap < BurstWindow;
        lastTap = now;
    }

    public bool TapQuiet(double now) => now - lastTap >= (burst ? BurstQuiet : SingleTapQuiet);

    /// <summary>A natural break happened. Returns false if the trigger does not apply (BuyBreak too soon).</summary>
    public bool Offer(InterstitialTrigger trigger, double now)
    {
        if (trigger == InterstitialTrigger.BuyBreak && pacing.SinceLastInterstitial < BuyBreakInterval) return false;
        double delay = trigger == InterstitialTrigger.Milestone ? MilestoneDelay
                     : trigger == InterstitialTrigger.DialogClosed ? DialogDelay : BuyDelay;
        double due = now + delay;
        if (!pending || due > dueAt) dueAt = due;
        pending = true;
        PendingTrigger = trigger;
        return true;
    }

    /// <summary>
    /// Ask once per tick. Show: consume the opportunity and show now. Wait: keep it (not due, or fingers busy).
    /// Dropped: a hard rule blocks it (LastDropReason says which).
    /// </summary>
    public InterstitialDecision Evaluate(double now, bool pointerDown, bool adsBlocked, bool uiBusy, bool adReady)
    {
        if (!pending) return InterstitialDecision.None;
        if (now > dueAt + OfferLifetime) return Drop("expired_waiting_for_quiet");
        if (adsBlocked) return Drop("ads_blocked");
        if (uiBusy) return Drop("ui_busy");
        if (!pacing.InterstitialAllowed) return Drop("pacing");
        if (!adReady) return Drop("not_ready");
        if (now < dueAt || pointerDown || !TapQuiet(now)) return InterstitialDecision.Wait;
        pending = false;
        return InterstitialDecision.Show;
    }

    InterstitialDecision Drop(string reason)
    {
        pending = false;
        LastDropReason = reason;
        return InterstitialDecision.Dropped;
    }
}
