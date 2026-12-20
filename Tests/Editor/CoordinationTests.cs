using System;
using System.Collections.Generic;
using System.IO;
using Natu.Presence.Coordination;
using Natu.Presence.Storage;
using NUnit.Framework;

namespace Natu.Presence.Tests
{
    internal sealed class CoordinationTests : TemporaryDataTest
    {
        [Test]
        public void GivesLeaseToMostRecentlyUsedEditor()
        {
            using (var a = LeaseBoard.Open(Data))
            using (var b = LeaseBoard.Open(Data))
            {
                Assert.That(a.Claim("a", 100, 100).Owned, Is.True);
                Assert.That(b.Claim("b", 90, 200).Owned, Is.False);
                Assert.That(b.Claim("b", 300, 300).Owned, Is.True);
                var lost = a.Claim("a", 100, 400);
                Assert.That(lost.Owned, Is.False);
                Assert.That(lost.Current.Acquired, Is.EqualTo(300));
                Assert.That(a.Claim("a", 500, 500).Owned, Is.True);
            }
        }

        [Test]
        public void TakesOverAfterExpiryLeaveAndReboot()
        {
            using (var board = LeaseBoard.Open(Data))
            {
                board.Claim("a", 1000, 1000);
                Assert.That(board.Claim("b", 0, 1000 + LeaseBoard.LeaseTtlMs).Owned, Is.False);
                Assert.That(board.Claim("b", 0, 1001 + LeaseBoard.LeaseTtlMs).Owned, Is.True);
                board.Leave("b", 50_000);
                Assert.That(board.Claim("a", 0, 50_001).Owned, Is.True);
                // 再起動すると時刻が 0 に戻り、以前の値のほうが大きくなる
                Assert.That(board.Claim("c", 5, 10).Owned, Is.True);
            }
        }

        [Test]
        public void DetectsDeadProcesses()
        {
            var me = new EditorInstance { Id = "me", ProcessId = EditorProcess.CurrentId, ProcessStartedUtc = EditorProcess.CurrentStartedUtc, Heartbeat = 0 };
            const long later = LeaseBoard.HeartbeatTtlMs * 10;
            Assert.That(LeaseBoard.IsAlive(me, later, EditorProcess.IsRunning), Is.True);
            me.ProcessStartedUtc -= 60_000; // 同じ番号が別のプロセスに再利用された場合
            Assert.That(LeaseBoard.IsAlive(me, later, EditorProcess.IsRunning), Is.False);
            Assert.That(EditorProcess.IsRunning(int.MaxValue, 0), Is.False);
        }

        [Test]
        public void HandsOverBetweenRunningEditors()
        {
            var gone = new List<string>();
            using (var board = LeaseBoard.Open(Data))
                board.Heartbeat(new EditorInstance { Id = "crashed", ProcessId = int.MaxValue, ProcessStartedUtc = 0, Heartbeat = -LeaseBoard.HeartbeatTtlMs });

            var clock = SystemClock.Instance;
            var now = clock.Stamp;
            using (var a = new EditorCoordinator(clock, "a", () => LeaseBoard.Open(Data), now, gone.AddRange, new SuspendDetector(clock)))
            using (var b = new EditorCoordinator(clock, "b", () => LeaseBoard.Open(Data), now - 1000, _ => { }, new SuspendDetector(clock)))
            {
                a.Start();
                Wait.Until(() => a.Owned, "a owns");
                b.Start();
                Wait.Until(() => b.Instances == 2, "b sees a");
                Assert.That(b.Owned, Is.False);

                b.NoteInteraction(clock.Stamp + 1);
                Wait.Until(() => b.Owned, "b takes over");
                Wait.Until(() => !a.Owned, "a notices", 15_000);

                b.Stop(true);
                a.NoteInteraction(clock.Stamp);
                Wait.Until(() => a.Owned, "a takes over after b leaves");
                Assert.That(gone, Does.Contain("crashed"));
            }
        }

        [Test]
        public void ChatboxStopsAsSoonAsAnotherEditorTakesTheLease()
        {
            using (var b = LeaseBoard.Open(Data))
            using (var a = new EditorCoordinator(Clock, "a", () => LeaseBoard.Open(Data), Clock.Stamp, _ => { }, new SuspendDetector(Clock)))
            {
                Assert.That(a.CanSendChatbox(), Is.False);
                a.Start();
                Wait.Until(() => a.Owned, "a owns");
                using (AtomicFile.Lock(Path.Combine(Data.Root, "runtime.lock")))
                    Assert.That(a.CanSendChatbox(), Is.True, "初回の読み取りも台帳作成用のロックを待たない");
                Clock.Advance(1);
                Assert.That(b.Claim("b", Clock.Stamp, Clock.Stamp).Owned, Is.True);
                Assert.That(a.Owned, Is.True, "次の調停周期はまだ来ていない");
                Assert.That(a.CanSendChatbox(), Is.False);
                b.Leave("b", Clock.Stamp);
                Assert.That(a.CanSendChatbox(), Is.False, "送信前の確認だけでは権利を取得しない");
            }
        }

        [Test]
        public void ChatboxStopsWhenTheCurrentLeaseCanNoLongerBeRead()
        {
            using (var a = new EditorCoordinator(Clock, "a", () => LeaseBoard.Open(Data), Clock.Stamp, _ => { }, new SuspendDetector(Clock)))
            {
                a.Start();
                Wait.Until(() => a.Owned, "a owns");
                Assert.That(a.CanSendChatbox(), Is.True);
                using (var db = SqliteConnection.Open(Data.RuntimeFile)) db.Execute("DROP TABLE lease");
                Assert.That(a.CanSendChatbox(), Is.False);
                Assert.That(a.Owned, Is.True, "送信用の確認で履歴の権利を変更しない");
            }
        }

        [Test]
        public void ChatboxReaderDoesNotRenewOrWriteTheLease()
        {
            using (var board = LeaseBoard.Open(Data))
            using (var reader = board.OpenReader())
            {
                board.Claim("a", 100, 100);
                Assert.That(reader.IsHolder("a", 100 + LeaseBoard.LeaseTtlMs), Is.True);
                Assert.That(reader.IsHolder("a", 101 + LeaseBoard.LeaseTtlMs), Is.False);
                Assert.Throws<SqliteException>(() => reader.Claim("b", 200, 200));
                Assert.That(board.IsHolder("a", 200), Is.True);
            }
        }

        [Test]
        public void WorksAloneWhenBoardIsUnavailable()
        {
            using (var a = new EditorCoordinator(Clock, "a", () => throw new IOException("denied"), Clock.Stamp, _ => { }, new SuspendDetector(Clock)))
            {
                a.Start();
                Wait.Until(() => a.TryTakeReport(out var report) && report.Owned, "owns alone");
                Assert.That(a.Owned, Is.True);
                Assert.That(a.CanSendChatbox(), Is.False, "台帳が使えない間は Discord と記録だけを継続する");
            }
        }

        [Test]
        public void ReplacesCorruptRuntimeFile()
        {
            Data.Ensure();
            File.WriteAllText(Data.RuntimeFile, new string('x', 8192));
            using (var board = LeaseBoard.Open(Data)) Assert.That(board.Claim("a", 1, 1).Owned, Is.True);
        }

        [Test]
        public void DetectsSuspension()
        {
            var detector = new SuspendDetector(Clock);
            Clock.Advance(2000);
            Assert.That(detector.Take(), Is.Null);
            var before = Clock.Stamp;
            Clock.Advance(3_600_000);
            Assert.That(detector.Take(), Is.EqualTo(new List<(long, long)> { (before, Clock.Stamp) }));
            Assert.That(detector.Take(), Is.Null);
        }
    }
}
