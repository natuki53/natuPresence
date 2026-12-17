using System;
using System.Diagnostics;

namespace Natu.Presence
{
    /// <summary>
    /// 時間の長さは Stamp（OS 全体で共通の単調増加クロック、ミリ秒）で測り、
    /// 保存する日時だけを UTC で扱う。Stamp は再起動で 0 に戻るため永続化しない。
    /// </summary>
    internal interface IClock
    {
        long Stamp { get; }
        DateTime UtcNow { get; }
    }

    internal sealed class SystemClock : IClock
    {
        public static readonly SystemClock Instance = new SystemClock();

        private static readonly double TicksToMs = 1000.0 / Stopwatch.Frequency;

        public long Stamp => (long)(Stopwatch.GetTimestamp() * TicksToMs);
        public DateTime UtcNow => DateTime.UtcNow;
    }

    internal static class UnixTime
    {
        private static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        public static long ToMs(DateTime utc) => (long)(utc.ToUniversalTime() - Epoch).TotalMilliseconds;
        public static DateTime FromMs(long ms) => Epoch.AddMilliseconds(ms);
    }
}
