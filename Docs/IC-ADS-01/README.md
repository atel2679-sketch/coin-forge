# IC-ADS-01 · Ad loading and showing (v1.0.2, versionCode 3)

Starting point: `main` at 0beba43 (v1.0.1). Unity 6000.3.27f1, GMA plugin 11.6.0. EditMode tests: **91/91** (63 old + 28 new).
Release AAB: `Builds/CoinForge-1.0.2-3.aab`, **36,872,024 bytes (36.9 MB)** (download size for the Redmi: 33.0 MB).

## What changed

| File | Change |
|---|---|
| `Core/AdSlot.cs` (new) | Lifecycle per format: Idle → Loading → Ready(loadedAt) → Showing → Idle, plus Failed(attempt, nextRetryAt). A load is refused while Loading, Ready, Showing or backing off. A Ready ad is never destroyed by another load. Backoff 10/20/40/80/160/300 s ±20 % (capped at 300), reset after a success. Stale after 55 min. One retry soon after returning to foreground or coming back online, but not sooner than 10 s after the failure. |
| `Core/InterstitialPolicy.cs` (new) | **Lazy load:** session ≥ 150 s **and** cooldown left ≤ 30 s. **Triggers:** dialog closed (+0.5 s), milestone (+1 s), purchase ≥ 8 min after the last interstitial (+0.5 s). **Waits for the fingers:** no pointer down; 0.5 s after a single tap; 2 s after a burst of taps. **Drops the opportunity on:** grace, cooldown, 60 s after a rewarded, a rewarded on screen, AdsBlocked, busy UI, no ready ad, or not usable within 5 s. |
| `Core/AdPacing.cs` | The 3-minute grace also restarts on return from the background (`MarkForeground`). Added `RewardedShowing`, cooldown left, and time since the last interstitial. |
| `Core/AdStats.cs` (new) + `AdStatsStore.cs` | Per-day counters per format (request, loaded, failed per error code, shown, earned, expired, show_failed), stored in PlayerPrefs. |
| `AdLog.cs` (new) | One line per event: `[AdLog] fmt= ev= code= msg= attempt= latencyMs= session=`. |
| `ReleaseLogging.cs` | Release builds keep filtering info logs, except lines tagged `[AdLog]` (whitelist handler). The stack trace for Log lines is off (one line per event). |
| `AdManager.cs` | Rewarded and interstitial run through `AdSlot`. See the details below. Consent before `Initialize`, `AdsBlocked` and `RewardFlow` (reward exactly once) are unchanged. |
| `CoinForgeUI*.cs` | Coin and buy taps call `NotifyTap`. A buy offers `Milestone` (crossing a multiple of 25) or `BuyBreak`. Closing Stats or How to Play, and the Prestige result, offer `DialogClosed`. Opening Stats no longer triggers an ad (`RaiseMilestoneMenu` removed). `adInFlight` is reset on every slot change unless the rewarded ad is on screen. `UiBusy` = dialog, tutorial, startup or a rewarded in flight. |
| Debug panel (dev only) | "Ad stats (today)", "Copy ad stats", "Ads: toggle forced load errors" (a non-existent unit id, so every request really fails). |

`AdManager` details:
- A 1 Hz tick with no JNI: retries and lazy loads.
- Stale check every 60 s, on return to the foreground, and before every Show. This is the only place `CanShowAd()` is called, plus right before Show.
- `RewardedReady` is read from the slot state, with no JNI and no 30 s cache.
- Show failed → log, slot back to Idle, reload, button back to "Loading…".
- No requests while offline.
- A resume caused by our own full-screen ad is not treated as a return from the background (found in the "after" run; see "Findings").

## Device measurements (Redmi Note 7, Android 10, test device)

Same script for both runs (`Tools/ad-playtest.sh`): fresh save, skip the tutorial, then repeat for 30 minutes:
- tap the coin and buy in the 3 visible rows;
- every 3rd cycle, open and close Stats;
- every 5th cycle, open and close How to Play;
- every 10 minutes, Boost (rewarded).
- **Minutes 12–17: Wi-Fi and data off** (PM correction).

Ads are closed only with BACK. Analysis: `Tools/adlog_summary.py`.

- **Before:** v1.0.1 plus `[AdLog]` lines only (instrumentation not committed).
- **After:** the signed v1.0.2 AAB, before the fix for the resume after an ad.

Test IDs and test devices always fill, so match rate can't be measured on the phone. That is what the offline window and the no-fill test below are for.

| | Before (v1.0.1) | After (v1.0.2) |
|---|---|---|
| Start → end temperature, cycles | 39 → 46 °C, 46 | 41 → 43 °C, 73 |
| **Rewarded** request / loaded / failed / shown / earned | 3 / 3 / 0 / 2 / 2 | 2 / 2 / 0 / 1 / 1 * |
| **Interstitial** request / loaded / failed / shown | 8 / 6 / 2 (code 0) / 5 | 5 / 5 / 0 / 4 |
| First interstitial request | 0.3 min (at app start) | 2.6 min (lazy) |
| Interstitial loaded → shown | 3.8 / 5.4 / 6.2 / 3.8 / 5.6 min | 1.2 / 1.6 / 1.0 / 1.6 min |
| Interstitial loaded but not shown at the end | 1 | 1 (loaded at 30.1 min, 0.2 min before the end) |
| Requests while offline (5 min) | interstitial ×2, 60 s apart, both failed (code 0, no network) | **0** |
| Ad ready again after NET_ON | rewarded: was still ready; interstitial: 58 s | rewarded: was still ready; interstitial: 20 s |
| Requests without exactly one loaded/failed | 0 | 0 |
| Banner loaded / failed | 22 / 4 | 24 / 5 |

\* The script's How to Play close tap missed (y=1598; without EEA consent the Close button is at y=1747). The dialog stayed open for one cycle and blocked the Boost tap at minute 10.5. This happened identically in both runs (same script); the Boost at minute 20.7 worked. The script is now fixed (y=1747).

Files: [before-adlog.txt](before-adlog.txt), [after-adlog.txt](after-adlog.txt), [before-summary.txt](before-summary.txt), [after-summary.txt](after-summary.txt), [before-run.txt](before-run.txt), [after-run.txt](after-run.txt).

### No fill → backoff (dev build, "forced load errors", 13 min)

The unit id doesn't exist, so the AdMob server answers **code 3 (no fill)** to every real request. Time between a failure and the next request:

| # | Rewarded | Interstitial | Target |
|---|---|---|---|
| 1 | 8.7 s | 12.3 s | 10 s ±20 % (+1 s tick) |
| 2 | 17.4 s | 23.4 s | 20 s ±20 % |
| 3 | 45.4 s | 40.5 s | 40 s ±20 % |
| 4 | 77.2 s | 79.5 s | 80 s ±20 % |
| 5 | 189.5 s | 148.4 s | 160 s ±20 % |
| 6 | 244.5 s | 300.5 s | 300 s cap |

- **Requests in 13 minutes:** 7 rewarded and 7 interstitial. The old code (fixed 30 s / 60 s) would make about 26 and 13.
- **First interstitial request:** at session 151 s.

File: [backoff-forced-nofill-adlog.txt](backoff-forced-nofill-adlog.txt).

## Criteria

| Criterion | Result |
|---|---|
| No double requests per format | ✅ Every request is followed by exactly one loaded/failed (before, after, backoff). Unit test `DuplicateLoadIsRefusedWhileLoading`. |
| No-fill requests follow the backoff | ✅ Table above (real code 3). Unit tests `BackoffDoublesFrom10To300AndResetsAfterSuccess` and `JitterStaysWithin20PercentAndCapAt300`. |
| Interstitial not loaded before session 150 s; loaded ones shown within 10 min | ✅ First load at 2.6 min (151 s with no fill). Loaded → shown 1.0–1.6 min. The only unshown one was loaded 12 s before the end of the run. |
| Rewarded button never active when no ad is ready or it's stale | ✅ The button reads `AdSlot.IsReady` (Ready and < 55 min). A stale ad at the tap is not shown and is reloaded. Unit test `StaleAfter55MinutesThenReloads`. |
| Tests pass | ✅ 91/91 |

## AdMob compliance (G)

- [x] **No interstitial when the app opens, returns from the background, or closes.** Grace 3 min from launch and from every return (`ReturnFromBackgroundBlocksForThreeMinutes`). There's no trigger on closing the app.
- [x] **No interstitial while a finger is down or right after a tap.** The pointer-down check, plus 0.5 s after a single tap and 2 s after a burst (`WaitsWhileFingerIsDown`, `RepeatedBuyTapsWaitTwoSecondsWithoutATap`).
- [x] **Rewarded only on the player's own tap, reward stated first, no auto-play.**
  - It's shown only from the Boost, Time Warp and Offline ×2 buttons.
  - The reward is stated on the button ("2x Boost · 2h", "Time Warp +4h · +N coins", "Watch ad: x2 · +N coins").
- [x] **Banner ≥ 16 dp from the buttons, nothing covering or imitating ads.**
  - The game UI starts at banner height + 16 dp (`CoinForgeUI.View.cs` Reflow), and the space is reserved even before the banner loads.
  - No UI element sits on the banner or looks like an ad.
- [x] **No ads during the tutorial, intro or consent form.** `AdsBlocked` (intro, startup, tutorial) blocks loading and showing. The consent form waits until the intro is over, and nothing is requested before consent (`Initialize` only after `CanRequestAds`).
- [x] **Test device registered, no clicks on production ads on our own phone.**
  - The Redmi hash is in `AdConfig.testDeviceIds`, and logcat shows "This request is sent from a test device".
  - The scripts close ads only with BACK and never tap an ad.

## Findings

1. **A full-screen ad pauses Unity** (`APP_CMD_PAUSE` → `RESUME`).
   - **Problem:** v1.0.2 as measured treated that resume as a return from the background, which added an extra 3-minute grace after every ad.
   - **Effect on the measured run:** stricter only: 3 min instead of 60 s after a rewarded; after an interstitial the 5-minute cooldown already covers it.
   - **Fix:** now ignored when our own ad was showing at pause. The fix is in the final AAB; tests are 91/91 with it.
2. **`shown` and `closed` are logged at the same time,** because ad callbacks only run on the Unity main thread after the resume. The order and counts are right; the time of `shown` is the close time.
3. **The first production consent form timed out** on the first launch after install (known since IC-06b); the 60 s retry shows it after the tutorial.
4. **The adb server restarts when Unity builds for Android.** The first "after" run lost logcat after minute 13 because a dev build ran at the same time, so the run was repeated with no build. Rule: no Unity build during a device measurement.

## For the PM

- **AdMob data:** match rate and show rate per unit, 14 days after v1.0.2 goes live. The eCPM floor has been Disabled since 17 Dec; this release changes request behaviour, not floors.
- **What each change does to the numbers:**
  - The floor change mainly affects **fill** (match rate).
  - The code mainly affects the **number of requests**: no interstitial requests on app open and none while offline, and no-fill backoff instead of every 30/60 s. Both lower the denominator of match rate and show rate.
- **Release notes (en-US):** "Improved stability of optional reward videos".
