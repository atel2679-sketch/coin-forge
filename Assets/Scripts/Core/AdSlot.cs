using System;

public enum AdSlotState { Idle, Loading, Ready, Showing, Failed }

/// <summary>
/// IC-ADS-01: lifecycle of one full-screen ad format (rewarded or interstitial). Pure logic, unit-tested; AdManager
/// does the SDK calls and reports back. Times are monotonic seconds (IClock.Realtime).
///
///   Idle --TryBeginLoad--> Loading --OnLoaded--> Ready --TryBeginShow--> Showing --OnClosed/OnShowFailed--> Idle
///                            \--OnLoadFailed--> Failed(attempt, nextRetryAt) --TryBeginLoad (when due)--> Loading
///   Ready --Expire (stale after 55 min / CanShowAd false)--> Idle
///
/// - Only one request at a time: TryBeginLoad is refused while Loading, Ready or Showing, and while a backoff runs.
/// - A Ready ad is never dropped by another load request.
/// - Backoff after a failed load (any error code, incl. 3 = no fill): 10, 20, 40, 80, 160, 300 s (cap), ±20 % jitter,
///   reset after a successful load.
/// </summary>
public sealed class AdSlot
{
    public const double BaseBackoff = 10, MaxBackoff = 300, Jitter = 0.2;
    public const double StaleAfter = 55 * 60;
    public const double MinRetryAfterFailure = 10;

    public string Format { get; }
    public AdSlotState State { get; private set; } = AdSlotState.Idle;
    /// <summary>Failed loads in a row (0 after a success). The next request is attempt Attempt + 1.</summary>
    public int Attempt { get; private set; }
    public double NextRetryAt { get; private set; }
    public double LoadedAt { get; private set; } = double.NaN;
    public double RequestedAt { get; private set; } = double.NaN;
    public double FailedAt { get; private set; } = double.NaN;

    /// <summary>Raised on every state change (UI: rewarded buttons; log; counters).</summary>
    public event Action<AdSlot> Changed;

    readonly Func<double> random;   // [0, 1)

    public AdSlot(string format, Func<double> random = null)
    {
        Format = format;
        var rng = new Random();
        this.random = random ?? rng.NextDouble;
    }

    public bool IsReady(double now) => State == AdSlotState.Ready && !IsStale(now);
    public bool IsStale(double now) => State == AdSlotState.Ready && now - LoadedAt >= StaleAfter;
    public bool RetryDue(double now) => State == AdSlotState.Failed && now >= NextRetryAt;
    public bool CanLoad(double now) => State == AdSlotState.Idle || RetryDue(now);

    /// <summary>Start a request if allowed. Returns false (and changes nothing) when a request would be a duplicate.</summary>
    public bool TryBeginLoad(double now)
    {
        if (!CanLoad(now)) return false;
        RequestedAt = now;
        Set(AdSlotState.Loading);
        return true;
    }

    public void OnLoaded(double now)
    {
        if (State != AdSlotState.Loading) return;
        Attempt = 0;
        LoadedAt = now;
        Set(AdSlotState.Ready);
    }

    public void OnLoadFailed(double now)
    {
        if (State != AdSlotState.Loading) return;
        Attempt++;
        FailedAt = now;
        NextRetryAt = now + BackoffFor(Attempt, random());
        Set(AdSlotState.Failed);
    }

    /// <summary>Delay after the n-th failure in a row: 10 * 2^(n-1) s, ±20 % jitter, never above 300 s.</summary>
    public static double BackoffFor(int failures, double random01)
    {
        double baseDelay = BaseBackoff * Math.Pow(2, Math.Max(0, failures - 1));
        if (baseDelay > MaxBackoff) baseDelay = MaxBackoff;
        double jittered = baseDelay * (1 + Jitter * (2 * random01 - 1));
        return Math.Min(MaxBackoff, jittered);
    }

    /// <summary>
    /// Back in the foreground or online again: allow one retry right away, but never sooner than 10 s after the
    /// failure. The backoff level is kept, so a failure after this retry waits the next (longer) step.
    /// </summary>
    public void RetrySoon(double now)
    {
        if (State != AdSlotState.Failed) return;
        NextRetryAt = Math.Min(NextRetryAt, Math.Max(now, FailedAt + MinRetryAfterFailure));
    }

    /// <summary>The ready ad is stale or no longer valid: caller destroys it; the slot can load again.</summary>
    public void Expire()
    {
        if (State != AdSlotState.Ready) return;
        LoadedAt = double.NaN;
        Set(AdSlotState.Idle);
    }

    public bool TryBeginShow(double now)
    {
        if (!IsReady(now)) return false;
        Set(AdSlotState.Showing);
        return true;
    }

    public void OnClosed() { if (State == AdSlotState.Showing) Set(AdSlotState.Idle); }

    /// <summary>Show failed: the ad is spent; back to Idle so the single reload path loads a new one.</summary>
    public void OnShowFailed() { if (State == AdSlotState.Showing) Set(AdSlotState.Idle); }

    void Set(AdSlotState next)
    {
        State = next;
        Changed?.Invoke(this);
    }
}
