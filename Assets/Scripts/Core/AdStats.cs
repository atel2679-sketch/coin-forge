using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

/// <summary>
/// IC-ADS-01: compact per-day ad counters per format (request, loaded, failed per error code, shown, earned, expired).
/// Serialized as one short line for PlayerPrefs:  2026-12-17|rewarded:request=3,loaded=2,failed.3=1;interstitial:...
/// A new day starts a fresh set. Parsing never throws (bad data = empty stats).
/// </summary>
public sealed class AdStats
{
    public string Day { get; private set; }
    readonly SortedDictionary<string, SortedDictionary<string, int>> counts =
        new SortedDictionary<string, SortedDictionary<string, int>>(StringComparer.Ordinal);

    public AdStats(string day) => Day = day ?? "";

    /// <summary>Counts an [AdLog] event. Only the counted events are kept; others (show, closed...) are ignored.</summary>
    public void Record(string format, string ev, int? code, string today)
    {
        if (today != Day) { Day = today; counts.Clear(); }
        string key;
        switch (ev)
        {
            case "request": case "loaded": case "shown": case "earned": case "expired": case "show_failed":
                key = ev; break;
            case "failed":
                key = "failed." + (code.HasValue ? code.Value.ToString(CultureInfo.InvariantCulture) : "x"); break;
            default: return;
        }
        if (!counts.TryGetValue(format, out var map)) counts[format] = map = new SortedDictionary<string, int>(StringComparer.Ordinal);
        map.TryGetValue(key, out int n);
        map[key] = n + 1;
    }

    public int Get(string format, string key) =>
        counts.TryGetValue(format, out var map) && map.TryGetValue(key, out int n) ? n : 0;

    public int FailedTotal(string format)
    {
        int total = 0;
        if (counts.TryGetValue(format, out var map))
            foreach (var kv in map) if (kv.Key.StartsWith("failed.", StringComparison.Ordinal)) total += kv.Value;
        return total;
    }

    public string Serialize()
    {
        var sb = new StringBuilder(Day).Append('|');
        bool firstFormat = true;
        foreach (var f in counts)
        {
            if (!firstFormat) sb.Append(';');
            firstFormat = false;
            sb.Append(f.Key).Append(':');
            bool first = true;
            foreach (var kv in f.Value)
            {
                if (!first) sb.Append(',');
                first = false;
                sb.Append(kv.Key).Append('=').Append(kv.Value.ToString(CultureInfo.InvariantCulture));
            }
        }
        return sb.ToString();
    }

    public static AdStats Parse(string text)
    {
        if (string.IsNullOrEmpty(text)) return new AdStats("");
        int bar = text.IndexOf('|');
        if (bar < 0) return new AdStats("");
        var stats = new AdStats(text.Substring(0, bar));
        foreach (var block in text.Substring(bar + 1).Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
        {
            int colon = block.IndexOf(':');
            if (colon <= 0) continue;
            var map = new SortedDictionary<string, int>(StringComparer.Ordinal);
            foreach (var pair in block.Substring(colon + 1).Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = pair.IndexOf('=');
                if (eq > 0 && int.TryParse(pair.Substring(eq + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) && n >= 0)
                    map[pair.Substring(0, eq)] = n;
            }
            stats.counts[block.Substring(0, colon)] = map;
        }
        return stats;
    }

    /// <summary>Human-readable summary (debug panel / "Copy ad stats").</summary>
    public string Summary()
    {
        var sb = new StringBuilder("Ad stats ").Append(Day.Length > 0 ? Day : "(none)");
        foreach (var f in counts)
        {
            sb.Append('\n').Append(f.Key).Append(": ");
            bool first = true;
            foreach (var kv in f.Value)
            {
                if (!first) sb.Append(' ');
                first = false;
                sb.Append(kv.Key).Append('=').Append(kv.Value.ToString(CultureInfo.InvariantCulture));
            }
        }
        return sb.ToString();
    }
}
