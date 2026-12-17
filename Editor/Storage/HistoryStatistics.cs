using System;
using System.Collections.Generic;
using System.Linq;

namespace Natu.Presence.Storage
{
    internal enum StatisticsUnit
    {
        Day,
        Week,
        Month,
    }

    internal struct StatisticsBar
    {
        public DateTime Start;
        public long WorkMs;
    }

    /// <summary>UTC の時間枠を、利用者の地方時での日・週・月にまとめる。</summary>
    internal static class HistoryStatistics
    {
        public static DateTime StartOf(StatisticsUnit unit, DateTime localDate)
        {
            var date = localDate.Date;
            switch (unit)
            {
                case StatisticsUnit.Week: return date.AddDays(-(((int)date.DayOfWeek + 6) % 7)); // 月曜始まり
                case StatisticsUnit.Month: return new DateTime(date.Year, date.Month, 1);
                default: return date;
            }
        }

        public static DateTime Next(StatisticsUnit unit, DateTime start, int count = 1)
        {
            switch (unit)
            {
                case StatisticsUnit.Week: return start.AddDays(7 * count);
                case StatisticsUnit.Month: return start.AddMonths(count);
                default: return start.AddDays(count);
            }
        }

        /// <summary>地方時の日付の始まりを含む時間枠の番号。</summary>
        public static long SlotOf(DateTime localDate, TimeZoneInfo zone)
        {
            var local = DateTime.SpecifyKind(localDate, DateTimeKind.Unspecified);
            // 夏時間の開始で存在しない時刻になる地域では、存在する時刻まで進める。
            while (zone.IsInvalidTime(local)) local = local.AddMinutes(15);
            return UnixTime.ToMs(TimeZoneInfo.ConvertTimeToUtc(local, zone)) / TimeSlot.LengthMs;
        }

        /// <summary>今日を含む直近 count 件の期間に分けて実作業時間を合計する。記録のない期間も 0 として返す。</summary>
        public static List<StatisticsBar> Bars(IEnumerable<TimeSlot> slots, StatisticsUnit unit, int count, DateTime localNow, TimeZoneInfo zone)
        {
            var first = Next(unit, StartOf(unit, localNow), -(count - 1));
            var bars = new List<StatisticsBar>(count);
            var index = new Dictionary<DateTime, int>(count);
            for (var i = 0; i < count; i++)
            {
                var start = Next(unit, first, i);
                index[start] = i;
                bars.Add(new StatisticsBar { Start = start });
            }
            foreach (var slot in slots)
            {
                var start = StartOf(unit, TimeZoneInfo.ConvertTimeFromUtc(slot.StartUtc, zone));
                if (!index.TryGetValue(start, out var i)) continue;
                var bar = bars[i];
                bar.WorkMs += slot.WorkMs;
                bars[i] = bar;
            }
            return bars;
        }

        public static long WorkSince(IEnumerable<TimeSlot> slots, DateTime localStart, TimeZoneInfo zone)
        {
            var from = SlotOf(localStart, zone);
            return slots.Where(s => s.Slot >= from).Sum(s => s.WorkMs);
        }
    }
}
