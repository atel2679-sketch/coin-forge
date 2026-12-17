using System;
using GoogleMobileAds.Api;
using GoogleMobileAds.Ump.Api;
using UnityEngine;

/// <summary>
/// AdMob manager (Google Mobile Ads Unity plugin v11).
/// - IC-04: UMP consent (GDPR) runs first; ads are initialized only once CanRequestAds() is true.
/// - IC-ADS-01: rewarded and interstitial each live in an <see cref="AdSlot"/> (Idle/Loading/Ready/Showing/Failed):
///   one request at a time, a ready ad is never thrown away by another load, exponential backoff after failures,
///   stale ads (55 min) are replaced, and there is exactly one reload path (after Closed / ShowFailed).
///   Rewarded: one is always kept ready. Interstitial: loaded lazily and shown only at natural breaks
///   (<see cref="InterstitialPolicy"/>). Every ad event is written as one "[AdLog]" line (kept in release builds).
/// - Rewards are granted exactly once (RewardFlow), only after the ad reports the reward.
/// - Banner: anchored adaptive at bottom; UI adds BannerHeightPx inset to the upgrade panel.
/// </summary>
public class AdManager : MonoBehaviour
{
    public static AdManager I { get; private set; }

    /// <summary>UI state that rules out an interstitial (dialog, tutorial, rewarded in flight). Set by CoinForgeUI.</summary>
    public static Func<bool> UiBusy;

    // IC-06: IDs come from Resources/AdConfig.asset (test IDs in Editor/Development Builds, production in release).
    AdConfig config;
    AdIds ids;

    [Header("Interstitial pacing (seconds)")]
    public float interstitialCooldown = 300;  // mandatory 5 min
    public float sessionGrace = 180;
    public float afterRewardedGrace = 60;

    [Header("Time Warp cooldown (seconds)")]
    public float timeWarpCooldown = 600;

    RewardedAd rewarded;
    InterstitialAd interstitial;
    BannerView banner;

    // Pacing, reward ordering, slot lifecycle and interstitial timing live in tested Core classes.
    readonly RewardFlow rewardFlow = new RewardFlow();
    AdPacing pacing;
    InterstitialPolicy interstitialPolicy;
    AdSlot rewardedSlot, interstitialSlot;
    float bannerHeightPx;

    static double Now => GameClock.Current.Realtime;

    /// <summary>Exact slot state: no JNI call (CanShowAd runs only right before Show and in the stale check).</summary>
    public bool RewardedReady => rewardedSlot != null && rewardedSlot.IsReady(Now);
    public bool RewardedShowing => rewardedSlot != null && rewardedSlot.State == AdSlotState.Showing;
    public bool TimeWarpReady => RewardedReady && Pacing.TimeWarpOffCooldown;
    AdPacing Pacing => pacing ??= new AdPacing(GameClock.Current)
    {
        InterstitialCooldown = interstitialCooldown,
        SessionGrace = sessionGrace,
        AfterRewardedGrace = afterRewardedGrace,
        TimeWarpCooldown = timeWarpCooldown
    };
    public float BannerHeightPx => banner != null ? bannerHeightPx : 0;

    void Awake()
    {
        if (I != null) { Destroy(gameObject); return; }
        I = this;
        mainThread = System.Threading.SynchronizationContext.Current;
        DontDestroyOnLoad(gameObject);
        config = AdConfig.Load();
        ids = config.Active;
#if DEVELOPMENT_BUILD || UNITY_EDITOR
        if (DebugForceLoadErrors) ids = new AdIds(ids.AppId, DebugBadUnit, DebugBadUnit, ids.Banner);
#endif
        _ = Pacing;   // session clock starts at launch, not at first ad
        interstitialPolicy = new InterstitialPolicy(Pacing);
        rewardedSlot = new AdSlot("rewarded");
        interstitialSlot = new AdSlot("interstitial");
        rewardedSlot.Changed += s => GameEvents.RaiseRewardedReady(s.IsReady(Now));
    }

    void OnEnable() => CoinForgePresentation.Changed += OnPresentationChanged;
    void OnDisable() => CoinForgePresentation.Changed -= OnPresentationChanged;

    void Start() => StartAfterConsent();

    // ================= CONSENT (UMP, IC-04) =================
    /// <summary>Raised when the privacy-options requirement becomes known or changes (UI shows/hides its button).</summary>
    public static event Action PrivacyOptionsChanged;

    const float ConsentRetrySeconds = 60;
    bool consentInFlight, consentKnown, consentStarted, consentFormPending;
    public bool StartupConsentPending { get; private set; } = true;

    public bool PrivacyOptionsRequired =>
        consentKnown && ConsentInformation.PrivacyOptionsRequirementStatus == PrivacyOptionsRequirementStatus.Required;

    /// <summary>
    /// Start order: ConsentInformation.Update -> LoadAndShowConsentFormIfRequired -> if CanRequestAds -> MobileAds.Initialize.
    /// Everything is asynchronous, so the tutorial and the game keep running. Failures (offline) are retried later.
    /// </summary>
    void StartAfterConsent()
    {
        consentStarted = true;
        // Consent stored by an earlier session already allows ads: start loading now, refresh consent in parallel.
        if (ConsentInformation.CanRequestAds()) Init();
        RequestConsent();
    }

    void RequestConsent()
    {
        if (consentInFlight) return;
        if (Application.internetReachability == NetworkReachability.NotReachable)
        {
            StartupConsentPending = false;
            Debug.Log("[Consent] Offline; retrying later");
            ScheduleConsentRetry();
            return;
        }
        consentInFlight = true;
        var request = new ConsentRequestParameters { ConsentDebugSettings = ConsentTestSettings() };
        ConsentInformation.Update(request, updateError => OnMain(() =>
        {
            if (updateError != null)
            {
                consentInFlight = false;
                StartupConsentPending = false;
                Debug.LogWarning($"[Consent] Update failed: {updateError.Message}");
                ScheduleConsentRetry();
                return;
            }
            consentFormPending = true;
            TryShowPendingConsent();
        }));
    }

    void TryShowPendingConsent()
    {
        if (!consentFormPending || CoinForgePresentation.IntroActive || CoinForgePresentation.TutorialActive) return;
        consentFormPending = false;
        Debug.Log("[Consent] presentation released after intro");
        ConsentForm.LoadAndShowConsentFormIfRequired(formError => OnMain(() =>
        {
            consentInFlight = false;
            StartupConsentPending = false;
            consentKnown = true;
            if (formError != null) Debug.LogWarning($"[Consent] Form failed: {formError.Message}");
            Debug.Log($"[Consent] status={ConsentInformation.ConsentStatus} canRequestAds={ConsentInformation.CanRequestAds()} " +
                      $"privacyOptions={ConsentInformation.PrivacyOptionsRequirementStatus}");
            PrivacyOptionsChanged?.Invoke();
            if (ConsentInformation.CanRequestAds()) Init();
            else ScheduleConsentRetry();
        }));
    }

    void OnPresentationChanged()
    {
        TryShowPendingConsent();
        TryStartLoading();
        if (CoinForgePresentation.AdsBlocked) HideBanner();
        else RestoreBanner();
    }

    void ScheduleConsentRetry()
    {
        CancelInvoke(nameof(RequestConsent));
        Invoke(nameof(RequestConsent), ConsentRetrySeconds);
    }

    // A full-screen ad pauses Unity (its AdActivity covers ours). That resume is not a return from the background.
    bool pausedByOwnAd;

    void OnApplicationPause(bool paused)
    {
        // Back from background (maybe online again): retry right away if ads never started.
        if (!paused && consentStarted && !initStarted && !consentInFlight) RequestConsent();
        if (rewardedSlot == null) return;
        if (paused)
        {
            pausedByOwnAd = rewardedSlot.State == AdSlotState.Showing || interstitialSlot.State == AdSlotState.Showing;
            return;
        }
        if (pausedByOwnAd) { pausedByOwnAd = false; return; }   // closed/failed callbacks follow on the main thread
        // IC-ADS-01: no interstitial in the first 3 minutes after a return; replace ads that went stale while away;
        // one immediate retry for a failed slot (still >= 10 s after its failure).
        Pacing.MarkForeground();
        double now = Now;
        rewardedSlot.RetrySoon(now);
        interstitialSlot.RetrySoon(now);
        if (sdkReady) CheckStale(now);
    }

    /// <summary>"Privacy settings" button: lets the user change or withdraw consent.</summary>
    public void ShowPrivacyOptions()
    {
        if (CoinForgePresentation.AdsBlocked) return;
        ConsentForm.ShowPrivacyOptionsForm(formError => OnMain(() =>
        {
            if (formError != null) Debug.LogWarning($"[Consent] Privacy options failed: {formError.Message}");
            Debug.Log($"[Consent] Privacy options closed; canRequestAds={ConsentInformation.CanRequestAds()}");
            PrivacyOptionsChanged?.Invoke();
            if (ConsentInformation.CanRequestAds()) Init();
        }));
    }

    // IC-06: registered test devices (AdConfig) may force the EEA consent flow in any build, so the release AAB's
    // consent form can be tested outside Europe. UMP ignores these settings on every device not in the list.
    // Release: launch with  am start ... -e unity "-ump-eea".  Dev builds: also the debug panel toggle.
    const string EeaLaunchArg = "-ump-eea";

    ConsentDebugSettings ConsentTestSettings()
    {
        bool eea = Array.IndexOf(Environment.GetCommandLineArgs(), EeaLaunchArg) >= 0;
#if DEVELOPMENT_BUILD || UNITY_EDITOR
        eea |= PlayerPrefs.GetInt(DebugEeaKey, 0) == 1;
#endif
        Debug.Log("[Consent] Test geography: " + (eea ? "EEA" : "device default"));
        return new ConsentDebugSettings
        {
            DebugGeography = eea ? DebugGeography.EEA : DebugGeography.Disabled,
            TestDeviceHashedIds = config.testDeviceIds
        };
    }

#if DEVELOPMENT_BUILD || UNITY_EDITOR
    // ---------- IC-04 consent testing (dev builds only) ----------
    public const string DebugEeaKey = "dbg_ump_eea";

    public static void DebugResetConsent()
    {
        ConsentInformation.Reset();
        Debug.Log("[Consent] Reset");
    }

    // ---------- IC-ADS-01 backoff testing (dev builds only) ----------
    // Rewarded/interstitial use a unit id that does not exist, so every real request fails (applies on restart).
    public const string DebugFailKey = "dbg_ads_fail";
    const string DebugBadUnit = "ca-app-pub-3940256099942544/1111111111";
    public static bool DebugForceLoadErrors => PlayerPrefs.GetInt(DebugFailKey, 0) == 1;
#endif

    bool initStarted;
    public void Init()
    {
        if (initStarted) return;
        initStarted = true;
        CancelInvoke(nameof(RequestConsent));
        Debug.Log("[Ads] MobileAds.Initialize (consent allows ads), test IDs: " + AdConfig.UsesTestIds);
        // IC-06: test devices get test ads even from production units (no invalid clicks on our own ads).
        MobileAds.SetRequestConfiguration(new RequestConfiguration { TestDeviceIds = config.testDeviceIds });
        // Plugin v11: every SDK callback may arrive on a background thread -> marshal with OnMain().
        MobileAds.Initialize(_ => OnMain(() =>
        {
            sdkReady = true;
            TryStartLoading();
        }));
    }

    // IC-06b review of IC-08: with stored consent, Init() runs during the intro. The SDK may initialize then, but no
    // ad (not even a hidden banner) is requested until the intro/startup/tutorial gates are released.
    bool sdkReady, loadingStarted;

    void TryStartLoading()
    {
        if (!sdkReady || loadingStarted || CoinForgePresentation.AdsBlocked) return;
        loadingStarted = true;
        nextStaleCheck = Now + StaleCheckSeconds;
        Tick();
        InvokeRepeating(nameof(Tick), TickSeconds, TickSeconds);
#if !CF_STORE_SHOTS   // IC-06 store-screenshot build: no banner on screen
        ShowBanner();
#endif
    }

    // SDK callbacks may arrive on background threads. Marshal them to Unity's main thread through the
    // SynchronizationContext captured in Awake. (MobileAdsEventExecutor only exists after MobileAds.Initialize,
    // so it cannot carry the UMP consent callbacks that must run *before* Initialize.)
    static System.Threading.SynchronizationContext mainThread;

    static void OnMain(Action a)
    {
        if (mainThread != null) mainThread.Post(_ => a(), null);
        else a();
    }

    // ================= SLOT HEARTBEAT (IC-ADS-01) =================
    // 1 Hz, plain arithmetic: retries/lazy loads; the stale check (with its one CanShowAd JNI call) runs every 60 s.
    const float TickSeconds = 1f;
    const double StaleCheckSeconds = 60;
    double nextStaleCheck;
    bool wasOffline;

    void Tick()
    {
        double now = Now;
        bool offline = Application.internetReachability == NetworkReachability.NotReachable;
        if (offline) { wasOffline = true; return; }        // retries wait while offline
        if (wasOffline)
        {
            wasOffline = false;                               // back online: one retry soon (>= 10 s after failure)
            rewardedSlot.RetrySoon(now);
            interstitialSlot.RetrySoon(now);
        }
        if (now >= nextStaleCheck) CheckStale(now);
        if (CoinForgePresentation.AdsBlocked) return;
        LoadRewarded(now);
#if !CF_STORE_SHOTS
        if (interstitialPolicy.ShouldLoad(interstitialSlot.CanLoad(now), CoinForgePresentation.AdsBlocked))
            LoadInterstitial(now);
#endif
    }

    void Update()
    {
        if (interstitialPolicy == null || !interstitialPolicy.HasPending) return;   // nothing to decide this frame
        double now = Now;
        bool pointerDown = Input.touchCount > 0 || Input.GetMouseButton(0);
        bool uiBusy = UiBusy != null && UiBusy();
        var decision = interstitialPolicy.Evaluate(now, pointerDown, CoinForgePresentation.AdsBlocked, uiBusy,
                                                   interstitialSlot.IsReady(now));
        if (decision == InterstitialDecision.Show) ShowInterstitial(now);
        else if (decision == InterstitialDecision.Dropped)
            Debug.Log($"[Ads] interstitial opportunity dropped: {interstitialPolicy.LastDropReason}");
    }

    /// <summary>Stale (55 min) or no longer showable ads are destroyed; the rewarded slot reloads at once.</summary>
    void CheckStale(double now)
    {
        nextStaleCheck = now + StaleCheckSeconds;
        if (rewardedSlot.State == AdSlotState.Ready)
        {
            if (rewardedSlot.IsStale(now)) ExpireRewarded("stale_55min");
            else if (rewarded == null || !rewarded.CanShowAd()) ExpireRewarded("cannot_show");
        }
        if (interstitialSlot.State == AdSlotState.Ready)
        {
            if (interstitialSlot.IsStale(now)) ExpireInterstitial("stale_55min");
            else if (interstitial == null || !interstitial.CanShowAd()) ExpireInterstitial("cannot_show");
        }
    }

    // ================= REWARDED =================
    void LoadRewarded(double now)
    {
        if (!sdkReady || !rewardedSlot.TryBeginLoad(now)) return;   // refused: already loading/ready/showing/backoff
        int attempt = rewardedSlot.Attempt + 1;
        AdLog.Event("rewarded", "request", null, null, attempt);
        RewardedAd.Load(ids.Rewarded, new AdRequest(), (ad, err) => OnMain(() =>
        {
            double t = Now, latency = (t - rewardedSlot.RequestedAt) * 1000;
            if (err != null || ad == null)
            {
                AdLog.Event("rewarded", "failed", err?.GetCode(), err?.GetMessage(), attempt, latency);
                ad?.Destroy();
                rewardedSlot.OnLoadFailed(t);
                return;
            }
            rewarded?.Destroy();
            rewarded = ad;
            ad.OnAdFullScreenContentOpened += () => OnMain(() => AdLog.Event("rewarded", "shown"));
            ad.OnAdFullScreenContentClosed += () => OnMain(OnRewardedClosed);
            ad.OnAdFullScreenContentFailed += e => OnMain(() => OnRewardedShowFailed(e));
            AdLog.Event("rewarded", "loaded", null, null, attempt, latency);
            rewardedSlot.OnLoaded(t);
        }));
    }

    void ExpireRewarded(string reason)
    {
        AdLog.Event("rewarded", "expired", null, reason);
        rewarded?.Destroy();
        rewarded = null;
        rewardedSlot.Expire();
        if (!CoinForgePresentation.AdsBlocked) LoadRewarded(Now);
    }

    /// <summary>Called by UI buttons: Boost2x, TimeWarp, OfflineDouble. False = not shown (button shows "Loading…").</summary>
    public bool ShowRewarded(RewardType type)
    {
        if (CoinForgePresentation.AdsBlocked || rewardedSlot == null) return false;
        if (type == RewardType.TimeWarp && !Pacing.TimeWarpOffCooldown) return false;
        double now = Now;
        if (rewardedSlot.IsStale(now)) { ExpireRewarded("stale_55min"); return false; }
        if (!rewardedSlot.IsReady(now)) return false;
        if (rewarded == null || !rewarded.CanShowAd()) { ExpireRewarded("cannot_show"); return false; }   // fresh check
        if (!rewardedSlot.TryBeginShow(now)) return false;

        Pacing.RewardedShowing = true;
        rewardFlow.Begin(type);
        AdLog.Event("rewarded", "show", null, type.ToString());
        rewarded.Show(_ => OnMain(() =>
        {
            AdLog.Event("rewarded", "earned", null, rewardFlow.Pending.ToString());
            if (rewardFlow.OnEarned()) Grant();
        }));
        return true;
    }

    void OnRewardedClosed()
    {
        AdLog.Event("rewarded", "closed");
        Pacing.MarkRewardedClosed();
        if (rewardFlow.OnClosed()) Grant();
        rewarded?.Destroy();
        rewarded = null;
        rewardedSlot.OnClosed();                 // the one reload path
        if (!CoinForgePresentation.AdsBlocked) LoadRewarded(Now);
    }

    void OnRewardedShowFailed(AdError error)
    {
        AdLog.Event("rewarded", "show_failed", error?.GetCode(), error?.GetMessage());
        Pacing.MarkRewardedClosed();
        rewardFlow.OnClosed();                   // ends the flight without a reward
        rewarded?.Destroy();
        rewarded = null;
        rewardedSlot.OnShowFailed();             // -> Idle -> reload (button back to "Loading…")
        if (!CoinForgePresentation.AdsBlocked) LoadRewarded(Now);
    }

    // Earned and Closed can arrive in either order on Android (RewardFlow grants on the second, exactly once).
    // Closed without Earned (user skipped) -> nothing is granted.
    void Grant()
    {
        if (rewardFlow.Pending == RewardType.TimeWarp) Pacing.MarkTimeWarpGranted();
        GameEvents.RaiseReward(rewardFlow.Pending);
    }

    // ================= INTERSTITIAL (lazy, natural breaks) =================
    /// <summary>The player tapped the coin or a buy button (interstitials wait for the fingers).</summary>
    public void NotifyTap() => interstitialPolicy?.OnTap(Now);

    /// <summary>A natural break: dialog closed, milestone reached, purchase. Shown later only if every rule allows.</summary>
    public void OfferInterstitial(InterstitialTrigger trigger)
    {
        if (interstitialPolicy == null || !interstitialPolicy.Offer(trigger, Now)) return;
        Debug.Log("[Ads] interstitial opportunity: " + trigger);
    }

    void LoadInterstitial(double now)
    {
        if (!sdkReady || !interstitialSlot.TryBeginLoad(now)) return;
        int attempt = interstitialSlot.Attempt + 1;
        AdLog.Event("interstitial", "request", null, null, attempt);
        InterstitialAd.Load(ids.Interstitial, new AdRequest(), (ad, err) => OnMain(() =>
        {
            double t = Now, latency = (t - interstitialSlot.RequestedAt) * 1000;
            if (err != null || ad == null)
            {
                AdLog.Event("interstitial", "failed", err?.GetCode(), err?.GetMessage(), attempt, latency);
                ad?.Destroy();
                interstitialSlot.OnLoadFailed(t);
                return;
            }
            interstitial?.Destroy();
            interstitial = ad;
            ad.OnAdFullScreenContentOpened += () => OnMain(() =>
            {
                Pacing.MarkInterstitialShown();
                AdLog.Event("interstitial", "shown");
            });
            ad.OnAdFullScreenContentClosed += () => OnMain(OnInterstitialClosed);
            ad.OnAdFullScreenContentFailed += e => OnMain(() => OnInterstitialShowFailed(e));
            AdLog.Event("interstitial", "loaded", null, null, attempt, latency);
            interstitialSlot.OnLoaded(t);
        }));
    }

    void ShowInterstitial(double now)
    {
        if (interstitialSlot.IsStale(now)) { ExpireInterstitial("stale_55min"); return; }
        if (interstitial == null || !interstitial.CanShowAd()) { ExpireInterstitial("cannot_show"); return; }
        if (!interstitialSlot.TryBeginShow(now)) return;
        AdLog.Event("interstitial", "show", null, interstitialPolicy.PendingTrigger.ToString());
        interstitial.Show();
    }

    // No reload here: the next interstitial is loaded lazily when the cooldown is almost over (InterstitialPolicy).
    void OnInterstitialClosed()
    {
        AdLog.Event("interstitial", "closed");
        interstitial?.Destroy();
        interstitial = null;
        interstitialSlot.OnClosed();
    }

    void OnInterstitialShowFailed(AdError error)
    {
        AdLog.Event("interstitial", "show_failed", error?.GetCode(), error?.GetMessage());
        interstitial?.Destroy();
        interstitial = null;
        interstitialSlot.OnShowFailed();
    }

    void ExpireInterstitial(string reason)
    {
        AdLog.Event("interstitial", "expired", null, reason);
        interstitial?.Destroy();
        interstitial = null;
        interstitialSlot.Expire();
    }

    // ================= BANNER =================
    // The SDK refreshes the banner by itself; "loaded" is logged for every refresh, "request" only for our LoadAd.
    void ShowBanner()
    {
        banner?.Destroy();
        AdSize size = AdSize.GetCurrentOrientationAnchoredAdaptiveBannerAdSizeWithWidth(AdSize.FullWidth);
        banner = new BannerView(ids.Banner, size, AdPosition.Bottom);
        bannerHeightPx = 0;
        banner.OnBannerAdLoaded += () => OnMain(() =>
        {
            AdLog.Event("banner", "loaded");
            bannerHeightPx = banner.GetHeightInPixels();   // read once per load, not per UI refresh
            if (CoinForgePresentation.AdsBlocked) banner.Hide();
        });
        banner.OnBannerAdLoadFailed += e => OnMain(() => AdLog.Event("banner", "failed", e?.GetCode(), e?.GetMessage()));
        if (CoinForgePresentation.AdsBlocked) banner.Hide();
        AdLog.Event("banner", "request");
        banner.LoadAd(new AdRequest());
    }

    public void HideBanner() => banner?.Hide();
    public void RestoreBanner()
    {
        if (!CoinForgePresentation.AdsBlocked) banner?.Show();
    }

    void OnDestroy()
    {
        rewarded?.Destroy();
        interstitial?.Destroy();
        banner?.Destroy();
    }
}
