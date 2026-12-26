using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Natu.Presence.Storage;

namespace Natu.Presence.Coordination
{
    /// <summary>「作業中のプロジェクト」の権利について、ある時点で確認できた事実。</summary>
    internal struct OwnershipReport
    {
        public bool Owned;
        /// <summary>この時刻まで Owned が正しいことを確認した。</summary>
        public long ConfirmedUntil;
        /// <summary>現在の権利を得た時刻（Owned のとき）。</summary>
        public long OwnedSince;
        /// <summary>前回の確認から今回までに権利を失っていれば、その時刻。</summary>
        public long? LostAt;
    }

    /// <summary>
    /// ハートビート、権利の更新、スリープの検出を 1 本のスレッドで行う。
    /// メインスレッドがビルドなどで止まっていても動き続けるため、処理中のプロセスが終了済みと誤認されない。
    /// </summary>
    internal sealed class EditorCoordinator : IDisposable
    {
        private const int SliceMs = 5000;
        private const int AloneIntervalMs = 10_000;
        private const int SharedIntervalMs = 3000;

        private readonly IClock _clock;
        private readonly Func<LeaseBoard> _open;
        private readonly Action<IReadOnlyCollection<string>> _onInstancesGone;
        private readonly AutoResetEvent _wake = new AutoResetEvent(false);
        private readonly ConcurrentQueue<OwnershipReport> _reports = new ConcurrentQueue<OwnershipReport>();
        private readonly EditorInstance _me;
        private readonly Thread _thread;
        private LeaseBoard _board;
        private volatile Func<LeaseBoard> _openReader;
        // 以下の読み取り専用接続はメインスレッドだけで管理する。
        private Func<LeaseBoard> _readerSource;
        private LeaseBoard _chatboxReader;
        private long _retryReadAt;
        private long _lastInteraction;
        private long _epoch = -1;
        private long _confirmedUntil;
        private long _nextOpenAttempt;
        private volatile bool _stopping;
        private volatile bool _leaveOnStop;
        private volatile bool _owned;
        private volatile bool _hasDecision;
        private volatile int _instances = 1;
        private bool _hadOwnership;
        private long _aloneSince;

        public EditorCoordinator(IClock clock, string instanceId, Func<LeaseBoard> open, long lastInteraction,
            Action<IReadOnlyCollection<string>> onInstancesGone, SuspendDetector suspend)
        {
            _clock = clock;
            _open = open;
            _onInstancesGone = onInstancesGone;
            _lastInteraction = lastInteraction;
            Suspend = suspend;
            _me = new EditorInstance { Id = instanceId, ProcessId = EditorProcess.CurrentId, ProcessStartedUtc = EditorProcess.CurrentStartedUtc };
            _thread = new Thread(Run) { IsBackground = true, Name = $"{Product.Name} coordinator" };
        }

        public SuspendDetector Suspend { get; }
        public bool Owned => _owned;
        public bool HasDecision => _hasDecision;
        /// <summary>起動中の natuPresence の数（このエディターを含む）。</summary>
        public int Instances => _instances;

        public void Start() => _thread.Start();

        public void NoteInteraction(long stamp)
        {
            Interlocked.Exchange(ref _lastInteraction, stamp);
            if (!_owned) _wake.Set();
        }

        public bool TryTakeReport(out OwnershipReport report) => _reports.TryDequeue(out report);

        /// <summary>送信直前にメインスレッドから呼ぶ。次の調停を待たずに他の Unity への移譲を検出する。</summary>
        public bool CanSendChatbox()
        {
            var open = _openReader;
            if (open != _readerSource)
            {
                // 台帳の復旧後は、古いファイルへの接続を再利用しない。
                _chatboxReader?.Dispose();
                _chatboxReader = null;
                _readerSource = open;
                _retryReadAt = 0;
            }
            var now = _clock.Stamp;
            if (_stopping || !_owned || open == null || now < _retryReadAt) return false;
            try
            {
                if (_chatboxReader == null) _chatboxReader = open();
                return _chatboxReader.IsHolder(_me.Id, now) && _openReader == open && _owned;
            }
            catch (SqliteException e) when (e.IsBusy && _chatboxReader != null)
            {
                // ロックを待たず、次の送信時に同じ接続で再確認する。
                return false;
            }
            catch (Exception e) when (e is SqliteException || e is IOException || e is UnauthorizedAccessException ||
                                      e is DllNotFoundException || e is EntryPointNotFoundException)
            {
                _chatboxReader?.Dispose();
                _chatboxReader = null;
                _retryReadAt = now + SharedIntervalMs;
                return false;
            }
        }

        /// <param name="leave">エディターの終了時は true。Domain Reload では権利と登録を残す。</param>
        public void Stop(bool leave)
        {
            if (_stopping) return;
            _leaveOnStop = leave;
            _stopping = true;
            _chatboxReader?.Dispose();
            _chatboxReader = null;
            _wake.Set();
            if (_thread.IsAlive) _thread.Join(3000);
        }

        public void Dispose() => Stop(false);

        private void Run()
        {
            var nextRound = 0L;
            try
            {
                while (!_stopping)
                {
                    Suspend.Tick();
                    var now = _clock.Stamp;
                    if (now >= nextRound)
                    {
                        Round(now);
                        nextRound = now + (_instances > 1 ? SharedIntervalMs : AloneIntervalMs);
                    }
                    if (!_wake.WaitOne(_instances > 1 ? SharedIntervalMs : SliceMs) || _stopping) continue;
                    // 連続した操作で書き込みが集中しないように間隔を空ける。
                    nextRound = Math.Min(nextRound, _clock.Stamp);
                    Thread.Sleep(200);
                }
                if (_leaveOnStop) _board?.Leave(_me.Id, _clock.Stamp);
            }
            catch (SqliteException)
            {
                // 終了処理の失敗は、期限切れによって解消される。
            }
            finally
            {
                _openReader = null;
                _board?.Dispose();
                _board = null;
            }
        }

        private void Round(long now)
        {
            try
            {
                if (_board == null)
                {
                    if (now < _nextOpenAttempt)
                    {
                        PublishAlone(now);
                        return;
                    }
                    _nextOpenAttempt = now + 60_000;
                    _board = _open();
                }
                var me = _me;
                me.Heartbeat = now;
                _board.Heartbeat(me);
                Publish(_board.Claim(_me.Id, Interlocked.Read(ref _lastInteraction), now), now);
                SweepInstances(now);
            }
            catch (SqliteException e) when (e.IsBusy)
            {
                // 次の周期で確認する。確認できるまで作業時間は確定しない。
            }
            catch (Exception e) when (e is SqliteException || e is IOException || e is UnauthorizedAccessException ||
                                      e is DllNotFoundException || e is EntryPointNotFoundException)
            {
                PresenceLog.Warn("coordination", "他の Unity エディターとの調停を利用できません。このエディターだけで動作します。", e);
                _board?.Dispose();
                _board = null;
                PublishAlone(now);
            }
        }

        private void PublishAlone(long now)
        {
            // Discord と記録は従来通り継続するが、台帳で確認できない間はチャットを送信しない。
            _openReader = null;
            _instances = 1;
            _owned = true;
            _hasDecision = true;
            if (!_hadOwnership) _aloneSince = now;
            _hadOwnership = true;
            _confirmedUntil = now;
            _reports.Enqueue(new OwnershipReport { Owned = true, OwnedSince = _aloneSince, ConfirmedUntil = now });
        }

        private void Publish(LeaseClaim claim, long now)
        {
            var report = new OwnershipReport { Owned = claim.Owned, ConfirmedUntil = now, OwnedSince = claim.Current.Acquired };
            if (_hadOwnership && claim.Current.Epoch != _epoch)
            {
                // 権利が 1 度だけ移ったなら、移った時刻が分かる。何度も移っていれば、最後に確認できた時刻まで戻す。
                var next = claim.Owned ? claim.Previous : claim.Current;
                report.LostAt = next.Epoch == _epoch + 1 ? Math.Max(next.Acquired, _confirmedUntil) : _confirmedUntil;
            }
            if (claim.Owned)
            {
                _epoch = claim.Current.Epoch;
                _confirmedUntil = now;
            }
            _hadOwnership = claim.Owned;
            _openReader = _board.OpenReader;
            _owned = claim.Owned;
            _hasDecision = true;
            _reports.Enqueue(report);
        }

        private void SweepInstances(long now)
        {
            var alive = 0;
            List<string> gone = null;
            foreach (var instance in _board.GetInstances())
            {
                if (instance.Id == _me.Id || LeaseBoard.IsAlive(instance, now, EditorProcess.IsRunning)) alive++;
                else (gone = gone ?? new List<string>()).Add(instance.Id);
            }
            _instances = Math.Max(1, alive);
            if (gone == null) return;
            foreach (var id in gone) _board.RemoveInstance(id);
            _onInstancesGone(gone);
        }
    }

    /// <summary>バックグラウンドの周期が大きく空いた区間を、スリープなどでプロセスが止まっていた時間として扱う。</summary>
    internal sealed class SuspendDetector
    {
        public const long ThresholdMs = 20_000;

        private readonly IClock _clock;
        private readonly List<(long Start, long End)> _gaps = new List<(long, long)>();
        private long _last;

        public SuspendDetector(IClock clock)
        {
            _clock = clock;
            _last = clock.Stamp;
        }

        public void Tick()
        {
            lock (_gaps)
            {
                var now = _clock.Stamp;
                if (now - _last > ThresholdMs) _gaps.Add((_last, now));
                _last = now;
            }
        }

        /// <summary>復帰直後に計測側が先に動いた場合も取りこぼさないように、取得時にも確認する。</summary>
        public List<(long Start, long End)> Take()
        {
            lock (_gaps)
            {
                Tick();
                if (_gaps.Count == 0) return null;
                var result = new List<(long, long)>(_gaps);
                _gaps.Clear();
                return result;
            }
        }
    }
}
