using System;
using System.Linq;
using Natu.Presence.Storage;
using NUnit.Framework;

namespace Natu.Presence.Tests
{
    internal sealed class HistoryStatisticsTests
    {
        private static readonly TimeZoneInfo Japan = TimeZoneInfo.CreateCustomTimeZone("JST", TimeSpan.FromHours(9), "JST", "JST");

        private static TimeSlot At(DateTime local, long ms) =>
            new TimeSlot { Slot = HistoryStatistics.SlotOf(local, Japan), WorkMs = ms };

        [Test]
        public void GroupsByLocalDay()
        {
            var slots = new[] { At(new DateTime(2026, 3, 1, 23, 45, 0), 1), At(new DateTime(2026, 3, 2, 0, 0, 0), 2), At(new DateTime(2026, 3, 2, 23, 45, 0), 4) };
            var bars = HistoryStatistics.Bars(slots, StatisticsUnit.Day, 3, new DateTime(2026, 3, 2, 12, 0, 0), Japan);
            Assert.That(bars.Select(b => b.WorkMs), Is.EqualTo(new long[] { 0, 1, 6 }));
            Assert.That(bars.Last().Start, Is.EqualTo(new DateTime(2026, 3, 2)));
        }

        [Test]
        public void StartsWeeksOnMondayAndMonthsOnFirst()
        {
            Assert.That(HistoryStatistics.StartOf(StatisticsUnit.Week, new DateTime(2026, 3, 8)), Is.EqualTo(new DateTime(2026, 3, 2)));
            Assert.That(HistoryStatistics.StartOf(StatisticsUnit.Week, new DateTime(2026, 3, 2, 5, 0, 0)), Is.EqualTo(new DateTime(2026, 3, 2)));
            Assert.That(HistoryStatistics.StartOf(StatisticsUnit.Month, new DateTime(2026, 2, 28)), Is.EqualTo(new DateTime(2026, 2, 1)));
        }

        [Test]
        public void SumsFromStartOfPeriod()
        {
            var slots = new[] { At(new DateTime(2026, 2, 28, 12, 0, 0), 1), At(new DateTime(2026, 3, 1, 0, 0, 0), 2) };
            Assert.That(HistoryStatistics.WorkSince(slots, new DateTime(2026, 3, 1), Japan), Is.EqualTo(2));
        }
    }
}
