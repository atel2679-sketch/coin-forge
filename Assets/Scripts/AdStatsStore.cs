using System;
using System.Globalization;
using UnityEngine;

/// <summary>IC-ADS-01: AdStats persisted in PlayerPrefs (local day). Saved with the game's regular PlayerPrefs.Save.</summary>
public static class AdStatsStore
{
    const string Key = "ad_stats_v1";
    static AdStats stats;

    static string Today => DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static AdStats Current
    {
        get
        {
            if (stats == null) stats = AdStats.Parse(PlayerPrefs.GetString(Key, ""));
            return stats;
        }
    }

    public static void Record(string format, string ev, int? code)
    {
        Current.Record(format, ev, code, Today);
        PlayerPrefs.SetString(Key, stats.Serialize());
    }

    public static string Summary() => Current.Summary();
}
