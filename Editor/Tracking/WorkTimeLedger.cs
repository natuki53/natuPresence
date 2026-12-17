using System;
using System.Collections.Generic;
using System.Linq;
using Natu.Presence.Coordination;
using Natu.Presence.Storage;

namespace Natu.Presence.Tracking
{
    internal enum WorkTimeKind
    {
        Work,
        Away,
        Processing,
    }

    internal enum ProcessingMode
    {
        None,
        /// <summary>ビルドやコンパイルなど、終わるまで作業が止まる処理。</summary>
        Foreground,
        /// <summary>ライトベイクなど、並行して作業できる処理。席を離れている間だけ処理時間に数える。</summary>
        Background,
    }

    internal readonly struct WorkTimeContext : IEquatable<WorkTimeContext>
    {
        public readonly ActivityKind Category;
        public readonly PlatformKind Platform;
        public readonly ProcessingMode Processing;

        public WorkTimeContext(ActivityKind category, PlatformKind platform, ProcessingMode processing = ProcessingMode.None)
        {
            Category = category;
            Platform = platform;
            Processing = processing;
        }

        public bool Equals(WorkTimeContext other) =>
            Category == other.Category && Platform == other.Platform && Processing == other.Processing;
    }

    /// <summary>
    /// 経過した時間を、実作業・離席・処理のどれか 1 つに振り分ける。
    /// 時間はいったん保留し、次のどちらかが分かった時点で確定する。
    /// ・その後に操作があり、このプロジェクトが作業中だったと確認できた → 実作業
    /// ・操作のないまま離席判定の時間を過ぎた、または別のプロジェクトで作業していた → 離席
    /// このため、離席に気づくまでの数分や、別の Unity エディターで作業した時間を二重に数えない。
    /// </summary>
    internal sealed class WorkTimeLedger
    {
        private const long MaxBridgeMs = 10 * 60 * 1000;

        private struct Span
        {
            public long Start;
            public long End;
            public long Utc;
            public WorkTimeContext Context;
        }

        private readonly WorkTimeBatch _batch;
        private readonly List<Span> _pending = new List<Span>();
        private long _cursor;
        private long _lastInteraction;
        private bool _owned;

        public WorkTimeLedger(WorkTimeBatch batch, long now, long lastInteraction)
        {
            _batch = batch;
            _cursor = now;
            _lastInteraction = Math.Min(now, lastInteraction);
        }

        /// <summary>離席とみなすまでの時間。0 なら離席を判定しない。</summary>
        public long IdleThresholdMs { get; set; } = 5 * 60 * 1000;

        public long LastInteraction => _lastInteraction;

        public bool IsAway(long now) => IdleThresholdMs > 0 && now - _lastInteraction > IdleThresholdMs;

        /// <summary>まだ確定していないが、このまま操作が続けば実作業になる時間。画面の表示に使う。</summary>
        public long PendingWorkMs(long now) => _owned && !IsAway(now) ? _pending.Sum(s => s.End - s.Start) : 0;

        /// <summary>前回から now までの時間を加える。</summary>
        /// <param name="gaps">スリープなどで止まっていた区間。どの時間にも数えない。</param>
        public void Advance(long now, DateTime utcNow, WorkTimeContext context, IReadOnlyList<(long Start, long End)> gaps = null)
        {
            if (now <= _cursor) return;
            var utc = UnixTime.ToMs(utcNow);
            var start = _cursor;
            _cursor = now;
            if (gaps != null)
            {
                foreach (var gap in gaps)
                {
                    Append(start, Math.Min(gap.Start, now), now, utc, context);
                    start = Math.Max(start, gap.End);
                }
            }
            Append(start, now, now, utc, context);
            SettleAway(now);
        }

        private void Append(long start, long end, long now, long utcNow, WorkTimeContext context)
        {
            if (end <= start) return;
            // 日時は現在の時計から逆算する。時計が変更されても、時間の長さには影響しない。
            var span = new Span { Start = start, End = end, Utc = utcNow - (now - start), Context = context };
            if (context.Processing == ProcessingMode.Foreground)
            {
                Emit(span, WorkTimeKind.Processing);
                return;
            }
            if (_pending.Count > 0)
            {
                var last = _pending[_pending.Count - 1];
                if (last.End == start && last.Context.Equals(context) && Math.Abs(last.Utc + (last.End - last.Start) - span.Utc) < 1000)
                {
                    last.End = end;
                    _pending[_pending.Count - 1] = last;
                    return;
                }
            }
            _pending.Add(span);
        }

        public void NoteInteraction(long stamp)
        {
            if (stamp <= _lastInteraction) return;
            SettleAway(stamp);
            _lastInteraction = stamp;
        }

        public void ApplyOwnership(OwnershipReport report)
        {
            if (_owned && report.LostAt is long lost)
            {
                SettleOwned(lost);
                _owned = false;
            }
            if (report.Owned)
            {
                if (!_owned) Settle(long.MinValue, report.OwnedSince, WorkTimeKind.Away);
                _owned = true;
                Settle(long.MinValue, IdleThresholdMs > 0 ? Math.Min(report.ConfirmedUntil, _lastInteraction) : report.ConfirmedUntil, WorkTimeKind.Work);
            }
            else
            {
                _owned = false;
                Settle(long.MinValue, report.ConfirmedUntil, WorkTimeKind.Away);
            }
        }

        /// <summary>エディターの終了や記録の停止で計測を終える。</summary>
        public void Close(long now)
        {
            if (_owned) SettleOwned(now);
            else Settle(long.MinValue, now, WorkTimeKind.Away);
        }

        /// <summary>until まで権利を持っていた区間を確定する。</summary>
        private void SettleOwned(long until)
        {
            Settle(long.MinValue, Math.Min(until, _lastInteraction), WorkTimeKind.Work);
            Settle(long.MinValue, until, IsAway(until) ? WorkTimeKind.Away : WorkTimeKind.Work);
        }

        private void SettleAway(long now)
        {
            if (IsAway(now)) Settle(_lastInteraction, now, WorkTimeKind.Away);
        }

        private void Settle(long from, long to, WorkTimeKind kind)
        {
            for (var i = 0; i < _pending.Count; i++)
            {
                var span = _pending[i];
                var start = Math.Max(span.Start, from);
                var end = Math.Min(span.End, to);
                if (end <= start) continue;
                _pending.RemoveAt(i--);
                if (span.Start < start) _pending.Insert(++i, Cut(span, span.Start, start));
                Emit(Cut(span, start, end), kind);
                if (end < span.End) _pending.Insert(++i, Cut(span, end, span.End));
            }
        }

        private static Span Cut(Span span, long start, long end) =>
            new Span { Start = start, End = end, Utc = span.Utc + (start - span.Start), Context = span.Context };

        private void Emit(Span span, WorkTimeKind kind)
        {
            if (kind == WorkTimeKind.Away && span.Context.Processing == ProcessingMode.Background) kind = WorkTimeKind.Processing;
            _batch.Add(kind, span.Context.Category, span.Context.Platform, span.Utc, span.End - span.Start);
        }

        // ---- Domain Reload をまたぐ保存

        public Dictionary<string, object> Save() => new Dictionary<string, object>
        {
            ["cursor"] = _cursor,
            ["lastInteraction"] = _lastInteraction,
            ["owned"] = _owned,
            ["pending"] = _pending.Select(s => (object)new List<object>
                { s.Start, s.End, s.Utc, (int)s.Context.Category, (int)s.Context.Platform, (int)s.Context.Processing }).ToList(),
        };

        /// <summary>保存した状態から続ける。Domain Reload にかかった時間は処理時間として数える。</summary>
        public static WorkTimeLedger Restore(Dictionary<string, object> state, WorkTimeBatch batch, long now, DateTime utcNow, PlatformKind platform)
        {
            var cursor = state.GetLong("cursor") ?? now;
            if (cursor > now) return new WorkTimeLedger(batch, now, now);
            var ledger = new WorkTimeLedger(batch, cursor, state.GetLong("lastInteraction") ?? cursor)
            {
                _owned = state.TryGetValue("owned", out var owned) && owned is bool flag && flag,
            };
            foreach (var item in state.GetList("pending") ?? new List<object>())
            {
                var n = ((List<object>)item).Cast<long>().ToArray();
                ledger._pending.Add(new Span
                {
                    Start = n[0], End = n[1], Utc = n[2],
                    Context = new WorkTimeContext((ActivityKind)n[3], (PlatformKind)n[4], (ProcessingMode)n[5]),
                });
            }
            var context = new WorkTimeContext(ActivityKind.Compiling, platform, ProcessingMode.Foreground);
            if (now - cursor <= MaxBridgeMs) ledger.Append(cursor, now, now, UnixTime.ToMs(utcNow), context);
            ledger._cursor = now;
            return ledger;
        }
    }

    /// <summary>確定した時間を 15 分の枠ごとにまとめ、書き込みの回数を減らす。</summary>
    internal sealed class WorkTimeBatch
    {
        private readonly Dictionary<(long, ActivityKind, PlatformKind), TimeSlot> _slots =
            new Dictionary<(long, ActivityKind, PlatformKind), TimeSlot>();

        public long WorkMs { get; private set; }

        public void Add(WorkTimeKind kind, ActivityKind category, PlatformKind platform, long utc, long durationMs)
        {
            while (durationMs > 0)
            {
                var slot = utc / TimeSlot.LengthMs;
                var part = Math.Min(durationMs, (slot + 1) * TimeSlot.LengthMs - utc);
                Merge(new TimeSlot
                {
                    Slot = slot, Category = category, Platform = platform,
                    WorkMs = kind == WorkTimeKind.Work ? part : 0,
                    AwayMs = kind == WorkTimeKind.Away ? part : 0,
                    ProcessingMs = kind == WorkTimeKind.Processing ? part : 0,
                });
                utc += part;
                durationMs -= part;
            }
        }

        public void Merge(TimeSlot added)
        {
            var key = (added.Slot, added.Category, added.Platform);
            _slots.TryGetValue(key, out var slot);
            added.WorkMs += slot.WorkMs;
            added.AwayMs += slot.AwayMs;
            added.ProcessingMs += slot.ProcessingMs;
            WorkMs += added.WorkMs - slot.WorkMs;
            _slots[key] = added;
        }

        public List<TimeSlot> Take()
        {
            var result = _slots.Values.ToList();
            _slots.Clear();
            WorkMs = 0;
            return result;
        }
    }
}
