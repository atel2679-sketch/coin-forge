#!/usr/bin/env bash
# IC-ADS-01: scripted play session on the Redmi Note 7 (1080x2340) for before/after ad measurements.
# Usage: Tools/ad-playtest.sh <minutes> <logfile>   (phone connected, Coin Forge installed)
# - Fresh save (pm clear), launch, skip the tutorial, then loop: tap the coin, buy in the three visible rows,
#   every 3rd cycle open+close Stats, every 5th cycle open+close How to Play, a Boost rewarded ad every 10 minutes.
# - Full-screen ads are only ever closed with BACK (never a tap on the ad). Rewarded: BACK after 35 s.
# - PM correction: minutes 12-17 the phone is offline (svc wifi/data disable), then online again, to see the request
#   pattern without network (test IDs always fill otherwise). Events with the phone's clock go to <logfile>.events.
# - logcat (Unity tag) is written to <logfile>; summarise with: grep -o '\[AdLog\].*' <logfile>
set -u
MIN=${1:-30}; LOG=${2:-adlog.txt}
DEV=c890abc
PKG=com.publicvoid.coinforge
ACT=$PKG/com.unity3d.player.UnityPlayerGameActivity
export MSYS_NO_PATHCONV=1
A() { adb -s "$DEV" "$@"; }
now() { date +%s; }
resumed() { A shell dumpsys activity activities | grep -m1 -E "mResumedActivity|topResumedActivity"; }
say() { echo "$(date +%T) $*"; }
EV="${LOG}.events"
event() { echo "$(A shell date +%H:%M:%S) $*" | tr -d '\r' >> "$EV"; say "$*"; }
temp() { A shell dumpsys battery | grep -m1 temperature | tr -dc '0-9'; }

handle_fullscreen() { # $1 = seconds before the first BACK
  local first=$1 t0; t0=$(now)
  while resumed | grep -q "AdActivity"; do
    if [ $(( $(now) - t0 )) -ge "$first" ]; then A shell input keyevent BACK; sleep 3; else sleep 2; fi
    [ $(( $(now) - t0 )) -gt 90 ] && { say "ad still open after 90 s"; break; }
  done
}

ensure_game() {
  local r; r=$(resumed)
  if echo "$r" | grep -q "AdActivity"; then say "interstitial/ad on screen"; handle_fullscreen 8; return; fi
  if ! echo "$r" | grep -q "$PKG"; then say "game not in front, relaunching"; A shell am start -n "$ACT" >/dev/null; sleep 8; fi
}

: > "$EV"
event "START temp=$(temp)"
say "fresh start"
A shell am force-stop "$PKG"; A shell pm clear "$PKG" >/dev/null
A logcat -c
A logcat -v time -s Unity:I > "$LOG" 2>&1 &
LOGPID=$!
A shell am start -n "$ACT" >/dev/null
sleep 14
A shell input tap 952 170      # Skip tutorial
sleep 3

T0=$(now); END=$(( T0 + MIN * 60 )); NEXT_REWARD=$(( T0 + 600 )); cycle=0
OFF_AT=$(( T0 + 12 * 60 )); ON_AT=$(( T0 + 17 * 60 )); net=on
while [ "$(now)" -lt "$END" ]; do
  cycle=$((cycle + 1))
  if [ "$net" = on ] && [ "$(now)" -ge "$OFF_AT" ] && [ "$(now)" -lt "$ON_AT" ]; then
    A shell svc wifi disable; A shell svc data disable; net=off; event "NET_OFF"
  elif [ "$net" = off ] && [ "$(now)" -ge "$ON_AT" ]; then
    A shell svc wifi enable; A shell svc data enable; net=on; event "NET_ON"
  fi
  ensure_game
  A shell 'for i in 1 2 3 4 5 6 7 8 9 10 11 12 13 14 15 16 17 18 19 20 21 22 23 24 25; do input tap 340 690; done'
  ensure_game
  for y in 1980 1750 1520; do A shell input tap 877 $y; sleep 0.4; done
  sleep 2; ensure_game
  if [ $((cycle % 3)) -eq 0 ]; then A shell input tap 633 1188; sleep 2; ensure_game; A shell input tap 540 1378; sleep 3; ensure_game; fi
  if [ $((cycle % 5)) -eq 0 ]; then A shell input tap 598 190; sleep 2; ensure_game; A shell input tap 785 1747; sleep 3; ensure_game; fi
  if [ "$(now)" -ge "$NEXT_REWARD" ]; then
    say "boost rewarded"; A shell input tap 860 645; sleep 4
    if resumed | grep -q "AdActivity"; then handle_fullscreen 35; else say "boost not available"; fi
    NEXT_REWARD=$(( $(now) + 600 ))
  fi
done
[ "$net" = off ] && { A shell svc wifi enable; A shell svc data enable; event "NET_ON (end)"; }
event "END cycles=$cycle temp=$(temp)"
sleep 5; kill $LOGPID 2>/dev/null
echo "AdLog summary:"; grep -o '\[AdLog\].*' "$LOG" | awk '{print $2, $3}' | sort | uniq -c
