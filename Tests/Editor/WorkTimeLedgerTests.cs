using System;
using System.Collections.Generic;
using System.Linq;
using Natu.Presence.Coordination;
using Natu.Presence.Storage;
using Natu.Presence.Tracking;
using NUnit.Framework;

namespace Natu.Presence.Tests
{
    internal sealed class WorkTimeLedgerTests
    {
        private const long Minute = 60_000;
        private static readonly WorkTimeContext Editing = new WorkTimeContext(ActivityKind.Material, PlatformKind.Windows);
        private static readonly WorkTimeContext Building = new WorkTimeContext(ActivityKind.Building, PlatformKind.Windows, ProcessingMode.Foreground);
        private static readonly WorkTimeContext Baking = new WorkTimeContext(ActivityKind.LightmapBaking, PlatformKind.Windows, ProcessingMode.Background);

        private FakeClock _clock;
        private WorkTimeBatch _batch;
        private WorkTimeLedger _ledger;
        private long _start;

        [SetUp]
        public void SetUp()
        {
            _clock = new FakeClock();
            _batch = new WorkTimeBatch();
            _start = _clock.Stamp;
            _ledger = new WorkTimeLedger(_batch, _start, _start);
        }

        private void Pass(long ms, WorkTimeContext context, bool interact)
        {
            _clock.Advance(ms);
            _ledger.Advance(_clock.Stamp, _clock.UtcNow, context);
            if (interact) _ledger.NoteInteraction(_clock.Stamp);
        }

        private void Own() => _ledger.ApplyOwnership(new OwnershipReport { Owned = true, OwnedSince = _start, ConfirmedUntil = _clock.Stamp });

        private (long Work, long Away, long Processing) Totals()
        {
            var slots = _batch.Take();
            return (slots.Sum(s => s.WorkMs), slots.Sum(s => s.AwayMs), slots.Sum(s => s.ProcessingMs));
        }

        [Test]
        public void CountsTimeBetweenInteractionsAsWork()
        {
            for (var i = 0; i < 10; i++) Pass(Minute, Editing, true);
            Own();
            Assert.That(Totals(), Is.EqualTo((10 * Minute, 0L, 0L)));
        }

        [Test]
        public void CountsIdleTimeFromLastInteraction()
        {
            Pass(Minute, Editing, true);
            for (var i = 0; i < 20; i++) Pass(Minute, Editing, false);
            Own();
            Assert.That(_ledger.IsAway(_clock.Stamp), Is.True);
            Pass(Minute, Editing, true);
            Pass(Minute, Editing, true);
            Own();
            Assert.That(Totals(), Is.EqualTo((2 * Minute, 21 * Minute, 0L)));
        }

        [TestCase(15, 10, true)]
        [TestCase(15, 16, false)]
        [TestCase(30, 29, true)]
        [TestCase(0, 600, true)]
        public void UsesConfiguredThreshold(int minutes, int pause, bool isWork)
        {
            _ledger.IdleThresholdMs = minutes * Minute;
            for (var i = 0; i < pause; i++) Pass(Minute, Editing, i == pause - 1);
            Own();
            _ledger.Close(_clock.Stamp);
            Assert.That(Totals(), Is.EqualTo(isWork ? (pause * Minute, 0L, 0L) : (0L, pause * Minute, 0L)));
        }

        [Test]
        public void SeparatesProcessingFromWork()
        {
            Pass(Minute, Editing, true);
            Pass(30 * Minute, Building, false);
            Own();
            _ledger.Close(_clock.Stamp);
            Assert.That(Totals(), Is.EqualTo((Minute, 0L, 30 * Minute)));
        }

        [Test]
        public void CountsBakingAsProcessingOnlyWhileAway()
        {
            for (var i = 0; i < 3; i++) Pass(Minute, Baking, true);
            for (var i = 0; i < 10; i++) Pass(Minute, Baking, false);
            Own();
            Assert.That(Totals(), Is.EqualTo((3 * Minute, 0L, 10 * Minute)));
        }

        [Test]
        public void IgnoresSuspendedTime()
        {
            Pass(Minute, Editing, true);
            var sleep = _clock.Stamp;
            _clock.Advance(8 * 60 * Minute);
            var gaps = new List<(long, long)> { (sleep, _clock.Stamp - 1000) };
            _ledger.Advance(_clock.Stamp, _clock.UtcNow, Editing, gaps);
            Own();
            _ledger.Close(_clock.Stamp);
            var totals = Totals();
            Assert.That(totals.Work + totals.Away, Is.EqualTo(Minute + 1000));
        }

        [Test]
        public void IsNotAffectedByClockChanges()
        {
            Pass(Minute, Editing, true);
            _clock.ShiftWallClock(-24 * 60 * Minute);
            Pass(Minute, Editing, true);
            _clock.ShiftWallClock(48 * 60 * Minute);
            Pass(Minute, Editing, true);
            Own();
            Assert.That(Totals(), Is.EqualTo((3 * Minute, 0L, 0L)));
        }

        [Test]
        public void SplitsAtSlotBoundaries()
        {
            Pass(20 * Minute, Editing, true);
            _ledger.IdleThresholdMs = 0;
            Own();
            var slots = _batch.Take().OrderBy(s => s.Slot).ToList();
            Assert.That(slots.Sum(s => s.WorkMs + s.AwayMs), Is.EqualTo(20 * Minute));
            Assert.That(slots.All(s => s.WorkMs + s.AwayMs <= TimeSlot.LengthMs));
            Assert.That(slots, Has.Count.EqualTo(2));
        }

        [Test]
        public void DoesNotCountTimeSpentInAnotherEditor()
        {
            for (var i = 0; i < 5; i++) Pass(Minute, Editing, true);
            Own();
            var lost = _clock.Stamp;
            for (var i = 0; i < 3; i++) Pass(Minute, Editing, false);
            _ledger.ApplyOwnership(new OwnershipReport { Owned = false, LostAt = lost, ConfirmedUntil = _clock.Stamp });
            var regained = _clock.Stamp;
            for (var i = 0; i < 2; i++) Pass(Minute, Editing, true);
            _ledger.ApplyOwnership(new OwnershipReport { Owned = true, OwnedSince = regained, ConfirmedUntil = _clock.Stamp });
            Assert.That(Totals(), Is.EqualTo((7 * Minute, 3 * Minute, 0L)));
        }

        [Test]
        public void ContinuesAcrossDomainReload()
        {
            for (var i = 0; i < 2; i++) Pass(Minute, Editing, true);
            var saved = Json.Serialize(_ledger.Save());
            _clock.Advance(20_000);
            _ledger = WorkTimeLedger.Restore(Json.ParseObject(saved), _batch, _clock.Stamp, _clock.UtcNow, PlatformKind.Windows);
            Pass(Minute, Editing, true);
            Own();
            Assert.That(Totals(), Is.EqualTo((3 * Minute, 0L, 20_000L)));
        }
    }
}
