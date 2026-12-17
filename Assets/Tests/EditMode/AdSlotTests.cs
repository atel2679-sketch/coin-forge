using NUnit.Framework;

/// IC-ADS-01 F1: one request at a time, ready ads kept, backoff, staleness, show failure.
public class AdSlotTests
{
    const double MidJitter = 0.5;   // random() = 0.5 -> no jitter
    static AdSlot NewSlot(double random = MidJitter) => new AdSlot("rewarded", () => random);

    [Test]
    public void DuplicateLoadIsRefusedWhileLoading()
    {
        var slot = NewSlot();
        Assert.IsTrue(slot.TryBeginLoad(0));
        Assert.IsFalse(slot.TryBeginLoad(1), "second request while loading");
        Assert.AreEqual(AdSlotState.Loading, slot.State);
    }

    [Test]
    public void ReadyAdIsNotDroppedByAnotherLoad()
    {
        var slot = NewSlot();
        slot.TryBeginLoad(0);
        slot.OnLoaded(2);
        Assert.IsFalse(slot.TryBeginLoad(3));
        Assert.AreEqual(AdSlotState.Ready, slot.State);
        Assert.IsTrue(slot.IsReady(3));
    }

    [Test]
    public void LoadIsRefusedWhileShowing()
    {
        var slot = NewSlot();
        slot.TryBeginLoad(0); slot.OnLoaded(1);
        Assert.IsTrue(slot.TryBeginShow(2));
        Assert.IsFalse(slot.TryBeginLoad(3));
        Assert.IsFalse(slot.TryBeginShow(3), "no second show of the same ad");
    }

    [Test]
    public void BackoffDoublesFrom10To300AndResetsAfterSuccess()
    {
        var slot = NewSlot();
        double now = 0;
        double[] expected = { 10, 20, 40, 80, 160, 300, 300 };
        foreach (double delay in expected)
        {
            Assert.IsTrue(slot.TryBeginLoad(now));
            slot.OnLoadFailed(now);
            Assert.AreEqual(delay, slot.NextRetryAt - now, 1e-9);
            Assert.IsFalse(slot.TryBeginLoad(now + delay - 0.01), "no request before the backoff ends");
            now += delay;
        }
        Assert.IsTrue(slot.TryBeginLoad(now));
        slot.OnLoaded(now + 1);
        Assert.AreEqual(0, slot.Attempt);
        slot.Expire();
        slot.TryBeginLoad(now + 2);
        slot.OnLoadFailed(now + 2);
        Assert.AreEqual(10, slot.NextRetryAt - (now + 2), 1e-9, "reset to 10 s after a success");
    }

    [Test]
    public void JitterStaysWithin20PercentAndCapAt300()
    {
        Assert.AreEqual(8, AdSlot.BackoffFor(1, 0.0), 1e-9);
        Assert.AreEqual(12, AdSlot.BackoffFor(1, 1.0), 1e-9);
        Assert.AreEqual(240, AdSlot.BackoffFor(6, 0.0), 1e-9);
        Assert.AreEqual(300, AdSlot.BackoffFor(6, 1.0), 1e-9, "never above 300 s");
        Assert.AreEqual(300, AdSlot.BackoffFor(40, 0.5), 1e-9);
    }

    [Test]
    public void RetrySoonRespectsTenSecondMinimum()
    {
        var slot = NewSlot();
        double now = 0;
        for (int i = 0; i < 4; i++) { slot.TryBeginLoad(now); slot.OnLoadFailed(now); now = slot.NextRetryAt; }
        // Failures at t=0, 10, 30, 70 -> after the 4th the next retry is at 150 (80 s). Back in the foreground 5 s
        // after that failure: one retry allowed, but not before 10 s after the failure (t=80).
        double failedAt = slot.FailedAt;
        slot.RetrySoon(failedAt + 5);
        Assert.AreEqual(failedAt + 10, slot.NextRetryAt, 1e-9);
        Assert.IsFalse(slot.TryBeginLoad(failedAt + 9));
        Assert.IsTrue(slot.TryBeginLoad(failedAt + 10));
    }

    [Test]
    public void StaleAfter55MinutesThenReloads()
    {
        var slot = NewSlot();
        slot.TryBeginLoad(0); slot.OnLoaded(0);
        Assert.IsTrue(slot.IsReady(55 * 60 - 1));
        Assert.IsTrue(slot.IsStale(55 * 60));
        Assert.IsFalse(slot.IsReady(55 * 60), "stale ad is not ready");
        Assert.IsFalse(slot.TryBeginShow(55 * 60), "stale ad is never shown");
        slot.Expire();
        Assert.AreEqual(AdSlotState.Idle, slot.State);
        Assert.IsTrue(slot.TryBeginLoad(55 * 60));
    }

    [Test]
    public void ShowFailedAndClosedReturnToIdleForOneReload()
    {
        var slot = NewSlot();
        slot.TryBeginLoad(0); slot.OnLoaded(1); slot.TryBeginShow(2);
        slot.OnShowFailed();
        Assert.AreEqual(AdSlotState.Idle, slot.State);
        Assert.IsTrue(slot.TryBeginLoad(3));
        Assert.IsFalse(slot.TryBeginLoad(3));
        slot.OnLoaded(4); slot.TryBeginShow(5); slot.OnClosed();
        Assert.AreEqual(AdSlotState.Idle, slot.State);
    }

    [Test]
    public void EveryStateChangeIsReported()
    {
        var slot = NewSlot();
        int changes = 0;
        slot.Changed += _ => changes++;
        slot.TryBeginLoad(0); slot.OnLoaded(1); slot.TryBeginShow(2); slot.OnClosed();
        Assert.AreEqual(4, changes);
    }

    [Test]
    public void LateCallbacksAreIgnored()
    {
        var slot = NewSlot();
        slot.OnLoaded(1);
        slot.OnLoadFailed(1);
        Assert.AreEqual(AdSlotState.Idle, slot.State);
    }
}
