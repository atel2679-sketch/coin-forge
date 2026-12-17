"""IC-ADS-01: summarise an [AdLog] logcat capture from Tools/ad-playtest.sh.

Usage: python -I Tools/adlog_summary.py <logcat.txt> [<logcat.txt.events>]

Reports per format: counts per event (failed per error code); whether every request got exactly one
loaded/failed; request times and gaps during the offline window (NET_OFF..NET_ON); seconds from NET_ON until a
rewarded ad was loaded again; for interstitials, how long each loaded ad waited until it was shown (or not).
"""
import re
import sys
from collections import Counter, defaultdict

LINE = re.compile(r"^(\d\d-\d\d) (\d\d):(\d\d):(\d\d)\.(\d+) .*?\[AdLog\] fmt=(\S+) ev=(\S+) code=(\S+) msg=(\S+) "
                  r"attempt=(\S+) latencyMs=(\S+) session=(\S+)")


def secs(h, m, s, frac):
    return int(h) * 3600 + int(m) * 60 + int(s) + float("0." + frac)


def clock_secs(text):
    h, m, s = text.split(":")
    return int(h) * 3600 + int(m) * 60 + float(s)


def main(path, events_path=None):
    events = []
    for line in open(path, encoding="utf-8", errors="replace"):
        m = LINE.search(line)
        if m:
            _, h, mi, s, fr, fmt, ev, code, msg, attempt, lat, sess = m.groups()
            events.append(dict(t=secs(h, mi, s, fr), fmt=fmt, ev=ev, code=code, msg=msg, attempt=attempt, lat=lat))
    marks = {}
    if events_path:
        for line in open(events_path, encoding="utf-8", errors="replace"):
            parts = line.split()
            if len(parts) >= 2 and parts[1].startswith("NET_") and parts[1] not in marks:
                marks[parts[1]] = clock_secs(parts[0])
            if len(parts) >= 2 and parts[1] in ("START", "END"):
                marks[parts[1]] = clock_secs(parts[0])
                print(line.strip())
    if not events:
        print("no [AdLog] lines")
        return
    t0 = marks.get("START", events[0]["t"])
    rel = lambda t: f"{(t - t0) / 60:5.1f}m"

    print(f"\n{len(events)} [AdLog] lines, {rel(events[0]['t'])} .. {rel(events[-1]['t'])}")
    for fmt in ("rewarded", "interstitial", "banner"):
        evs = [e for e in events if e["fmt"] == fmt]
        if not evs:
            continue
        c = Counter(e["ev"] if e["ev"] != "failed" else f"failed.{e['code']}" for e in evs)
        print(f"\n== {fmt}: " + ", ".join(f"{k}={v}" for k, v in sorted(c.items())))

        # pairing: every request -> exactly one loaded/failed before the next request
        if fmt != "banner":
            open_req, double, orphan = None, 0, 0
            for e in evs:
                if e["ev"] == "request":
                    if open_req is not None:
                        double += 1
                    open_req = e
                elif e["ev"] in ("loaded", "failed"):
                    if open_req is None:
                        orphan += 1
                    open_req = None
            print(f"   pairing: requests without a result before the next request = {double}, "
                  f"results without a request = {orphan}, open at end = {1 if open_req else 0}")

        # offline window
        if "NET_OFF" in marks and "NET_ON" in marks:
            off, on = marks["NET_OFF"], marks["NET_ON"]
            reqs = [e for e in evs if e["ev"] == "request" and off <= e["t"] <= on]
            fails = Counter(e["code"] for e in evs if e["ev"] == "failed" and off <= e["t"] <= on + 5)
            times = [round(e["t"] - off) for e in reqs]
            gaps = [times[i] - times[i - 1] for i in range(1, len(times))]
            print(f"   offline {rel(off)}..{rel(on)}: {len(reqs)} requests at +{times} s after NET_OFF, gaps {gaps} s, "
                  f"failures by code {dict(fails)}")
            after = [e for e in evs if e["t"] > on and e["ev"] == "loaded"]
            if after:
                print(f"   first {fmt} loaded {after[0]['t'] - on:.0f} s after NET_ON")

        if fmt == "interstitial":
            waits, pending = [], None
            for e in evs:
                if e["ev"] == "loaded":
                    pending = e["t"]
                elif e["ev"] == "shown" and pending is not None:
                    waits.append(round((e["t"] - pending) / 60, 1))
                    pending = None
                elif e["ev"] == "expired":
                    pending = None
            unused = 1 if pending is not None else 0
            print(f"   loaded->shown waits (min): {waits}; loaded but never shown at the end: {unused}")

    print("\nTimeline (non-banner):")
    for e in events:
        if e["fmt"] != "banner":
            extra = f" code={e['code']}" if e["code"] != "-" else ""
            extra += f" msg={e['msg']}" if e["msg"] != "-" else ""
            extra += f" attempt={e['attempt']}" if e["attempt"] != "-" else ""
            extra += f" {e['lat']}ms" if e["lat"] != "-" else ""
            print(f"  {rel(e['t'])} {e['fmt']:<12} {e['ev']:<11}{extra}")


if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2] if len(sys.argv) > 2 else None)
