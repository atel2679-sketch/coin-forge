using NUnit.Framework;

/// IC-ADS-01 F2/F3: lazy interstitial loading and natural-break triggers.
public class InterstitialPolicyTests
{
    FakeClock clock;
    AdPacing pacing;
    InterstitialPolicy policy;

    [SetUp]
    public void SetUp()
    {
        clock = new FakeClock();
        pacing = new AdPacing(clock);
        policy = new InterstitialPolicy(pacing);
    }

    double Now => clock.Realtime;

    InterstitialDecision Eval(bool pointerDown = false, bool blocked = false, bool busy = false, bool ready = true) =>
        policy.Evaluate(Now, pointerDown, blocked, busy, ready);

    // ---------- lazy load ----------
    [Test]
    public void NoLoadInFirst150Seconds()
    {
        clock.Advance(149);
        Assert.IsFalse(policy.ShouldLoad(true, false));
        clock.Advance(1);
        Assert.IsTrue(policy.ShouldLoad(true, false));
    }

    [Test]
    public void AfterShowLoadsAgainOnlyWhenCooldownHas30SecondsLeft()
    {
        clock.Advance(200);
        pacing.MarkInterstitialShown();
        clock.Advance(269);
        Assert.IsFalse(policy.ShouldLoad(true, false), "31 s of cooldown left");
        clock.Advance(1);
        Assert.IsTrue(policy.ShouldLoad(true, false), "30 s left");
    }

    [Test]
    public void NoLoadWhenBlockedOrSlotBusy()
    {
        clock.Advance(400);
        Assert.IsFalse(policy.ShouldLoad(true, true), "ads blocked");
        Assert.IsFalse(policy.ShouldLoad(false, false), "slot loading/ready/backoff");
    }

    [Test]
    public void ReturnFromBackgroundRestartsTheLoadWindow()
    {
        clock.Advance(400);
        pacing.MarkForeground();
        clock.Advance(100);
        Assert.IsFalse(policy.ShouldLoad(true, false));
        clock.Advance(50);
        Assert.IsTrue(policy.ShouldLoad(true, false));
    }

    // ---------- triggers ----------
    [Test]
    public void DialogCloseShowsHalfASecondLater()
    {
        clock.Advance(200);
        policy.OnTap(Now);                      // the Close tap
        policy.Offer(InterstitialTrigger.DialogClosed, Now);
        clock.Advance(0.4);
        Assert.AreEqual(InterstitialDecision.Wait, Eval());
        clock.Advance(0.1);
        Assert.AreEqual(InterstitialDecision.Show, Eval());
        Assert.AreEqual(InterstitialDecision.None, Eval(), "consumed");
    }

    [Test]
    public void MilestoneShowsOneSecondLater()
    {
        clock.Advance(200);
        policy.Offer(InterstitialTrigger.Milestone, Now);
        clock.Advance(0.9);
        Assert.AreEqual(InterstitialDecision.Wait, Eval());
        clock.Advance(0.1);
        Assert.AreEqual(InterstitialDecision.Show, Eval());
    }

    [Test]
    public void BuyBreakNeedsEightMinutesSinceLastInterstitial()
    {
        clock.Advance(200);
        pacing.MarkInterstitialShown();
        clock.Advance(479);
        Assert.IsFalse(policy.Offer(InterstitialTrigger.BuyBreak, Now));
        clock.Advance(1);
        policy.OnTap(Now);
        Assert.IsTrue(policy.Offer(InterstitialTrigger.BuyBreak, Now));
        clock.Advance(0.5);
        Assert.AreEqual(InterstitialDecision.Show, Eval());
    }

    [Test]
    public void BlockedByGrace()
    {
        clock.Advance(100);
        policy.Offer(InterstitialTrigger.Milestone, Now);
        clock.Advance(1);
        Assert.AreEqual(InterstitialDecision.Dropped, Eval());
        Assert.AreEqual("pacing", policy.LastDropReason);
    }

    [Test]
    public void BlockedByCooldown()
    {
        clock.Advance(200);
        pacing.MarkInterstitialShown();
        clock.Advance(100);
        policy.Offer(InterstitialTrigger.DialogClosed, Now);
        clock.Advance(1);
        Assert.AreEqual(InterstitialDecision.Dropped, Eval());
    }

    [Test]
    public void BlockedWithin60SecondsAfterRewardedAndWhileItShows()
    {
        clock.Advance(200);
        pacing.RewardedShowing = true;
        policy.Offer(InterstitialTrigger.Milestone, Now);
        clock.Advance(1);
        Assert.AreEqual(InterstitialDecision.Dropped, Eval(), "rewarded on screen");
        pacing.MarkRewardedClosed();
        clock.Advance(59);
        policy.Offer(InterstitialTrigger.Milestone, Now);
        clock.Advance(1);
        Assert.AreEqual(InterstitialDecision.Show, Eval(), "60 s after the rewarded closed");
        pacing.MarkRewardedClosed();
        clock.Advance(30);
        policy.Offer(InterstitialTrigger.Milestone, Now);
        clock.Advance(1);
        Assert.AreEqual(InterstitialDecision.Dropped, Eval(), "31 s after the rewarded closed");
    }

    [Test]
    public void BlockedByAdsBlockedBusyUiOrNoAd()
    {
        clock.Advance(200);
        policy.Offer(InterstitialTrigger.Milestone, Now); clock.Advance(1);
        Assert.AreEqual(InterstitialDecision.Dropped, Eval(blocked: true));
        policy.Offer(InterstitialTrigger.Milestone, Now); clock.Advance(1);
        Assert.AreEqual(InterstitialDecision.Dropped, Eval(busy: true));
        policy.Offer(InterstitialTrigger.Milestone, Now); clock.Advance(1);
        Assert.AreEqual(InterstitialDecision.Dropped, Eval(ready: false));
    }

    [Test]
    public void WaitsWhileFingerIsDown()
    {
        clock.Advance(200);
        policy.Offer(InterstitialTrigger.Milestone, Now);
        clock.Advance(1);
        Assert.AreEqual(InterstitialDecision.Wait, Eval(pointerDown: true));
        Assert.AreEqual(InterstitialDecision.Show, Eval());
    }

    [Test]
    public void RepeatedBuyTapsWaitTwoSecondsWithoutATap()
    {
        clock.Advance(600);
        policy.OnTap(Now);
        clock.Advance(0.5);
        policy.OnTap(Now);                      // second tap < 2 s -> burst
        policy.Offer(InterstitialTrigger.BuyBreak, Now);
        clock.Advance(1.9);
        Assert.AreEqual(InterstitialDecision.Wait, Eval(), "only 1.9 s since the last tap");
        clock.Advance(0.1);
        Assert.AreEqual(InterstitialDecision.Show, Eval());
    }

    [Test]
    public void OpportunityExpiresIfTappingNeverStops()
    {
        clock.Advance(200);
        policy.Offer(InterstitialTrigger.Milestone, Now);
        for (int i = 0; i < 20; i++)
        {
            clock.Advance(0.4);
            policy.OnTap(Now);
            var d = Eval();
            if (d == InterstitialDecision.Dropped) { Assert.AreEqual("expired_waiting_for_quiet", policy.LastDropReason); return; }
            Assert.AreEqual(InterstitialDecision.Wait, d);
        }
        Assert.Fail("opportunity should expire");
    }

    [Test]
    public void ReturnFromBackgroundBlocksForThreeMinutes()
    {
        clock.Advance(600);
        pacing.MarkForeground();
        clock.Advance(179);
        policy.Offer(InterstitialTrigger.Milestone, Now); clock.Advance(0.5);
        Assert.AreEqual(InterstitialDecision.Dropped, Eval());
        clock.Advance(1);
        policy.Offer(InterstitialTrigger.Milestone, Now); clock.Advance(1);
        Assert.AreEqual(InterstitialDecision.Show, Eval());
    }
}
