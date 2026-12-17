using System;
using System.Collections.Generic;

namespace Natu.Presence.Detection
{
    /// <summary>
    /// 始まりと終わりがある処理（ビルド、コンパイルなど）を管理する。
    /// 終了の通知が届かない場合に備え、実行中かどうかの確認と制限時間で必ず解除する。
    /// </summary>
    internal sealed class OperationTracker
    {
        private const long ProbeGraceMs = 3000;

        private sealed class Operation
        {
            public long Started;
            public long LastRunning;
            public Func<bool> IsRunning;
            public long LimitMs;
        }

        private readonly Dictionary<ActivityKind, Operation> _operations = new Dictionary<ActivityKind, Operation>();

        public event Action Began;

        /// <summary>処理が終わったときに、種類と所要時間を通知する。timedOut は終了の通知がなかったことを表す。</summary>
        public event Action<ActivityKind, long, bool> Ended;

        public bool IsActive(ActivityKind kind) => _operations.ContainsKey(kind);

        public long? StartedAt(ActivityKind kind) => _operations.TryGetValue(kind, out var operation) ? operation.Started : (long?)null;

        /// <param name="isRunning">処理が続いているかを公開 API で確かめる関数。確かめられないなら null。</param>
        public void Begin(ActivityKind kind, long now, Func<bool> isRunning, long limitMs)
        {
            if (_operations.TryGetValue(kind, out var current))
            {
                current.LastRunning = now;
                current.IsRunning = current.IsRunning ?? isRunning;
                return;
            }
            _operations[kind] = new Operation { Started = now, LastRunning = now, IsRunning = isRunning, LimitMs = limitMs };
            Began?.Invoke();
        }

        public void End(ActivityKind kind, long now) => Finish(kind, now, false);

        public void Tick(long now)
        {
            if (_operations.Count == 0) return;
            List<ActivityKind> stale = null;
            foreach (var pair in _operations)
            {
                var operation = pair.Value;
                // 制限時間は、確認する手段がない処理だけに使う。長いビルドを途中で打ち切らない。
                if (operation.IsRunning != null)
                {
                    if (SafeProbe(operation.IsRunning))
                    {
                        operation.LastRunning = now;
                        continue;
                    }
                    if (now - operation.LastRunning < ProbeGraceMs) continue;
                }
                else if (now - operation.Started < operation.LimitMs) continue;
                (stale = stale ?? new List<ActivityKind>()).Add(pair.Key);
            }
            if (stale == null) return;
            foreach (var kind in stale) Finish(kind, now, true);
        }

        private void Finish(ActivityKind kind, long now, bool timedOut)
        {
            if (!_operations.TryGetValue(kind, out var operation)) return;
            _operations.Remove(kind);
            Ended?.Invoke(kind, now - operation.Started, timedOut);
        }

        private static bool SafeProbe(Func<bool> probe)
        {
            try
            {
                return probe();
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
