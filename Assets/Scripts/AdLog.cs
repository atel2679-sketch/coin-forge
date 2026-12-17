using System.Globalization;
using System.Text;
using UnityEngine;

/// <summary>
/// IC-ADS-01: one-line ad event log, kept in release builds (ReleaseLogging whitelists the "[AdLog]" tag) so a
/// release build on a test phone can be measured with  adb logcat -s Unity | grep AdLog.
///   [AdLog] fmt=rewarded ev=request code=- msg=- attempt=1 latencyMs=- session=152
/// Every event also feeds the per-day counters (AdStats).
/// </summary>
public static class AdLog
{
    public const string Tag = "[AdLog]";
    static readonly StringBuilder sb = new StringBuilder(160);

    public static double SessionSeconds => Time.realtimeSinceStartupAsDouble;

    public static void Event(string format, string ev, int? code = null, string message = null,
                             int? attempt = null, double? latencyMs = null)
    {
        AdStatsStore.Record(format, ev, code);
        var inv = CultureInfo.InvariantCulture;
        sb.Clear();
        sb.Append(Tag).Append(" fmt=").Append(format).Append(" ev=").Append(ev)
          .Append(" code=").Append(code.HasValue ? code.Value.ToString(inv) : "-")
          .Append(" msg=").Append(Clean(message))
          .Append(" attempt=").Append(attempt.HasValue ? attempt.Value.ToString(inv) : "-")
          .Append(" latencyMs=").Append(latencyMs.HasValue ? System.Math.Round(latencyMs.Value).ToString(inv) : "-")
          .Append(" session=").Append(System.Math.Round(SessionSeconds).ToString(inv));
        Debug.Log(sb.ToString());
    }

    // Single token for grep/awk: spaces -> '_', at most 80 chars.
    static string Clean(string s)
    {
        if (string.IsNullOrEmpty(s)) return "-";
        s = s.Trim().Replace(' ', '_').Replace('\n', '_').Replace('\r', '_').Replace('\t', '_');
        return s.Length > 80 ? s.Substring(0, 80) : s;
    }
}
