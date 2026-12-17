using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;

namespace Natu.Presence
{
    /// <summary>処理を 1 本のスレッドで順番に実行する。データベースの接続はこのスレッドだけが使う。</summary>
    internal sealed class BackgroundQueue : IDisposable
    {
        private readonly Queue<Action> _queue = new Queue<Action>();
        private readonly Thread _thread;
        private bool _stopping;

        public BackgroundQueue(string name)
        {
            _thread = new Thread(Run) { IsBackground = true, Name = $"{Product.Name} {name}" };
            _thread.Start();
        }

        public bool Post(Action action)
        {
            lock (_queue)
            {
                if (_stopping) return false;
                _queue.Enqueue(action);
                Monitor.Pulse(_queue);
                return true;
            }
        }

        /// <summary>積まれた処理を終えてから停止する。時間内に終わらなければ false。</summary>
        public bool Stop(int timeoutMs)
        {
            lock (_queue)
            {
                _stopping = true;
                Monitor.Pulse(_queue);
            }
            return _thread.Join(timeoutMs);
        }

        public void Dispose() => Stop(2000);

        private void Run()
        {
            while (true)
            {
                Action action;
                lock (_queue)
                {
                    while (_queue.Count == 0 && !_stopping) Monitor.Wait(_queue);
                    if (_queue.Count == 0) return;
                    action = _queue.Dequeue();
                }
                try
                {
                    action();
                }
                catch (ThreadAbortException)
                {
                    throw;
                }
                catch (Exception e)
                {
                    PresenceLog.Warn("background:" + e.GetType().Name, "バックグラウンド処理に失敗しました。", e);
                }
            }
        }
    }

    /// <summary>別スレッドの結果をメインスレッドに戻す。</summary>
    internal sealed class MainThreadDispatcher
    {
        private readonly ConcurrentQueue<Action> _queue = new ConcurrentQueue<Action>();

        public void Post(Action action) => _queue.Enqueue(action);

        public void Drain()
        {
            while (_queue.TryDequeue(out var action))
            {
                try
                {
                    action();
                }
                catch (Exception e)
                {
                    PresenceLog.Warn("dispatch:" + e.GetType().Name, "処理結果の反映に失敗しました。", e);
                }
            }
        }
    }
}
