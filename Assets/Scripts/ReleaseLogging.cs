#if !DEVELOPMENT_BUILD && !UNITY_EDITOR
using System;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// IC-06: release builds drop Debug.Log info lines ([Ads], [Consent], ...) from logcat; warnings, errors and
/// exceptions are still written so crashes stay diagnosable. (QA logs such as IC04_PERF / IC05_PLAYTEST are not
/// compiled into release at all.)
/// IC-ADS-01: one exception, the "[AdLog]" ad event lines, so ad loading can be measured on a release build via adb.
/// </summary>
static class ReleaseLogging
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void Apply()
    {
        var logger = Debug.unityLogger;
        if (logger.logHandler is Whitelist) return;
        logger.logHandler = new Whitelist(logger.logHandler);
        logger.filterLogType = LogType.Log;
    }

    sealed class Whitelist : ILogHandler
    {
        readonly ILogHandler inner;
        public Whitelist(ILogHandler inner) => this.inner = inner;

        public void LogFormat(LogType logType, Object context, string format, params object[] args)
        {
            if (logType == LogType.Log && !IsAdLog(format, args)) return;
            inner.LogFormat(logType, context, format, args);
        }

        public void LogException(Exception exception, Object context) => inner.LogException(exception, context);

        // Debug.Log(msg) arrives as format "{0}" with the message as the only argument.
        static bool IsAdLog(string format, object[] args) =>
            (format != null && format.StartsWith(AdLog.Tag, StringComparison.Ordinal)) ||
            (args != null && args.Length == 1 && args[0] is string s && s.StartsWith(AdLog.Tag, StringComparison.Ordinal));
    }
}
#endif
