# Changelog — Coin Forge

## v1.0.2 (versionCode 3) — 2026-12-17 — Ad loading (IC-ADS-01)
Play release notes (en-US): "Improved stability of optional reward videos"

### Ads
- Rewarded and interstitial each run through one ad slot (Idle → Loading → Ready → Showing → Idle, plus Failed):
  never two requests at once, a ready ad is never thrown away by another load, one reload path after Closed or
  ShowFailed.
- Failed loads (including no fill) back off 10 → 20 → 40 → 80 → 160 → 300 s (±20 % jitter), reset after a success.
  No requests while offline or in the background; one retry soon after coming back (at least 10 s after the failure).
- Ads older than 55 minutes are replaced (checked every 60 s, on return to the foreground and right before showing).
- Rewarded buttons (Boost, Time Warp, Offline ×2) are active only while an ad is ready and fresh; otherwise
  "Loading…". A failed show resets the button.
- Interstitial: loaded lazily (session ≥ 150 s and cooldown ≤ 30 s left) and shown only at natural breaks —
  after closing Stats / How to Play / the Prestige result, 1 s after a building milestone (every 25), or after a
  purchase at least 8 minutes since the last one — never while a finger is down, never right after a tap, never
  during intro, consent, tutorial or Welcome Back, never in the first 3 minutes after launch or return, never within
  60 s of a rewarded ad. Opening Stats no longer shows an ad.

### Measurement
- "[AdLog]" one-line ad events (request, loaded, failed, show, shown, show_failed, closed, expired, earned) are kept
  in release builds for adb measurements; per-day counters per format in PlayerPrefs (debug panel: "Copy ad stats").

## v1.0.1 (versionCode 2) — 2026-11-08 — Startup, intro and app icon
### Startup
- Removed the Unity splash screen ("Made with Unity" and the Unity logo).
- Start-up screen: coin/hammer icon (160dp) on the game colour #1E1A16 — in the Android window background and
  Unity's static loading image — placed where the intro coin appears, so launcher → loading → intro is one
  continuous scene with no white/black flash from the app. Android 12+ system splash background is #1E1A16 too.
- IC-08 intro: animated forge intro (full 2.3 s on first launch, short 1.2 s on return, tap to skip),
  then consent, then the tutorial.

### Ads
- No ad is requested or shown while the intro, the startup dialogs or the tutorial are on screen; the consent form
  waits until the intro has finished. Consent still comes before MobileAds.Initialize.

### App icon
- New adaptive icon (forge background + coin/hammer foreground scaled into the 66dp safe zone), plus round and
  legacy icons from app_icon_512 (512×512). No Unity logo in the launcher.

## v1.0.0 (versionCode 1) — 2026-11-08 — Initial release (Internal testing)
Engine: Unity 6000.3.27f1 · Google Mobile Ads 11.6.0 · Min API 25 · Target API 36 · IL2CPP arm64
Package: com.publicvoid.coinforge · Commit: b0880cf

### Gameplay
- Tap-to-earn core loop; tap value scales with 5% of income/sec.
- 10 buildings (Coin Press → Galaxy Mint); cost = Base × r^n (r 1.10–1.15).
- Milestones: ×2 output every 25 units of a building.
- Buy x1 / x10 / Max with exact geometric cost.
- Prestige: Gems = floor(sqrt(lifetime / 1e9)); +2% income per Gem; Boost timer kept on reset.
- Offline earnings: 50% efficiency, 8-hour cap, clock-rollback protection.
- Big-number formatting (K, M, B, T … Dc, then aa, ab …).
- Balance pass IC-05/05b: T2 ≈ 0:40, T3 ≈ 3:00, T4 ≈ 8–9 min for an active player.

### Monetization (AdMob)
- Rewarded: 2x Boost 2h (stacks to 8h), Time Warp +4h income (10-min cooldown,
  shown when next new building is > 3 min away), Offline earnings ×2.
- Rewards granted only after completion; race between reward/close callbacks handled (exactly once).
- Interstitial: after Prestige / opening Stats; 3-min session grace, 5-min cooldown,
  60 s after any rewarded; never during tutorial.
- Adaptive banner at bottom with 16dp safety gap above it.
- UMP consent (GDPR) before ad init; Privacy settings button when required.
- Production ad IDs in AdConfig; development builds use Google test IDs automatically.

### UI / UX
- Final art set (IC-03): 10 buildings, coins, gems, feature icons, 9-slice panels and buttons, VFX.
- English UI, safe-area support (notch/punch-hole), 16:9 to 20:9 layouts.
- 5-step first-run tutorial (skippable) + How to Play screen with live values from game settings.
- Welcome Back popup, Stats and Prestige dialogs.

### Technical
- Event-driven architecture (GameEvents bus); save via PlayerPrefs JSON with saveVersion 2
  and corrupted-save fallback.
- Performance: 59.9 FPS avg, P95 16.7 ms, 0 GC collections (Redmi Note 7).
- 63 EditMode tests (rewards, boost cap, Time Warp, offline, Buy Max, prestige, save, ad IDs).
- R8/minify enabled with keep rules for Google Mobile Ads + UMP.
- Debug panel, playtest bot and QA logs excluded from release builds (verified by scan script).

### Known limitations
- Consent form shows a default icon until the app is linked to its Play listing in AdMob.
- English only.
