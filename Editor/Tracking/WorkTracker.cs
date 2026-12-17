using System;
using System.Collections.Generic;
using System.Linq;
using Natu.Presence.Coordination;
using Natu.Presence.Storage;

namespace Natu.Presence.Tracking
{
    /// <summary>1 つの Unity エディターのセッションを計測し、差分を定期的に履歴へ書き込む。</summary>
    internal sealed class WorkTracker
    {
        private const long FlushIntervalMs = 60_000;
        private const long FirstFlushMs = 5000;

        private readonly HistoryService _history;
        private readonly IClock _clock;
        private readonly ProjectRecord _project;
        private readonly string _instanceId;
        private readonly WorkTimeBatch _batch = new WorkTimeBatch();
        private WorkTimeLedger _ledger;
        private SessionRecord _session;
        private long _nextFlush;
        private bool _closed;

        public WorkTracker(HistoryService history, IClock clock, ProjectRecord project, string instanceId, long lastInteraction)
        {
            _history = history;
            _clock = clock;
            _project = project;
            _instanceId = instanceId;
            _ledger = new WorkTimeLedger(_batch, clock.Stamp, lastInteraction);
            BeginSession();
        }

        /// <summary>Domain Reload の前に保存した状態から、同じセッションを続ける。</summary>
        public static WorkTracker Restore(HistoryService history, IClock clock, ProjectRecord project, string instanceId,
            Dictionary<string, object> state, PlatformKind platform)
        {
            var tracker = new WorkTracker(history, clock, project, instanceId, clock.Stamp);
            if (state == null || state.GetString("project") != project.Id || !Guid.TryParseExact(state.GetString("session"), "D", out var id) ||
                state.GetObject("ledger") == null) return tracker;
            tracker._session.Id = id.ToString("D");
            tracker._session.StartedUtc = state.GetLong("startedUtc") ?? tracker._session.StartedUtc;
            tracker._ledger = WorkTimeLedger.Restore(state.GetObject("ledger"), tracker._batch, clock.Stamp, clock.UtcNow, platform);
            return tracker;
        }

        public Dictionary<string, object> Save() => new Dictionary<string, object>
        {
            ["project"] = _project.Id, ["session"] = _session.Id, ["startedUtc"] = _session.StartedUtc, ["ledger"] = _ledger.Save(),
        };

        public string SessionId => _session.Id;
        public bool IsAway(long now) => _ledger.IsAway(now);
        /// <summary>まだ履歴に書き込んでいない実作業時間。</summary>
        public long UnsavedWorkMs => _batch.WorkMs + _ledger.PendingWorkMs(_clock.Stamp);

        public int IdleMinutes
        {
            set => _ledger.IdleThresholdMs = value * 60_000L;
        }

        private void BeginSession()
        {
            _session = new SessionRecord
            {
                Id = Guid.NewGuid().ToString("D"), ProjectId = _project.Id, InstanceId = _instanceId, StartedUtc = UnixTime.ToMs(_clock.UtcNow),
            };
            _nextFlush = _clock.Stamp + FirstFlushMs;
        }

        public void ApplyOwnership(OwnershipReport report) => _ledger.ApplyOwnership(report);

        /// <param name="interaction">最後に操作があった時刻。</param>
        public void Tick(WorkTimeContext context, long interaction, IReadOnlyList<(long Start, long End)> gaps)
        {
            var now = _clock.Stamp;
            var utc = _clock.UtcNow;
            interaction = Math.Min(interaction, now);
            if (interaction > _ledger.LastInteraction)
            {
                // 操作の時点までを先に加える。長い中断の後の操作で、中断していた時間が実作業にならないようにするため。
                _ledger.Advance(interaction, utc.AddMilliseconds(interaction - now), context, gaps);
                _ledger.NoteInteraction(interaction);
            }
            _ledger.Advance(now, utc, context, gaps);
            if (now >= _nextFlush) Flush();
        }

        public void RecordEvent(WorkEventKind kind, WorkEventOutcome outcome, PlatformKind platform, long durationMs)
        {
            var item = new WorkEvent
            {
                Id = Guid.NewGuid().ToString("D"), SessionId = _session.Id, Kind = kind, Outcome = outcome, Platform = platform,
                Utc = UnixTime.ToMs(_clock.UtcNow), DurationMs = durationMs,
            };
            var session = _session;
            _history.Change(store => store.AddEvent(_project, session, item));
        }

        public void Flush()
        {
            _nextFlush = _clock.Stamp + FlushIntervalMs;
            var slots = _batch.Take();
            var session = _session;
            // 時計が戻されても、終了時刻が開始時刻より前にならないようにする。
            var utc = Math.Max(session.StartedUtc, UnixTime.ToMs(_clock.UtcNow));
            _history.Run(store =>
            {
                store?.AddTime(_project, session, slots, utc);
                return true;
            }, null, error =>
            {
                // 他のプロセスによるロックなどで失敗した分は、次の書き込みに含める。
                PresenceLog.Warn("tracker:flush", "作業時間を書き込めませんでした。次回まとめて書き込みます。", error);
                if (_closed || session != _session) return;
                foreach (var slot in slots) _batch.Merge(slot);
            });
        }

        /// <summary>計測を終えてセッションを閉じる。</summary>
        public void Close()
        {
            if (_closed) return;
            _ledger.Close(_clock.Stamp);
            Flush();
            _closed = true;
            var session = _session;
            var utc = Math.Max(session.StartedUtc, UnixTime.ToMs(_clock.UtcNow));
            _history.Run(store =>
            {
                store?.EndSession(session.Id, utc);
                return true;
            }, null);
        }

        /// <summary>履歴が削除された後に、それまでの時間を引き継がず新しいセッションを始める。</summary>
        public void Restart()
        {
            _batch.Take();
            _ledger = new WorkTimeLedger(_batch, _clock.Stamp, _clock.Stamp) { IdleThresholdMs = _ledger.IdleThresholdMs };
            BeginSession();
        }
    }
}
