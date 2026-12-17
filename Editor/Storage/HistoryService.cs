using System;

namespace Natu.Presence.Storage
{
    internal enum HistoryStatus
    {
        Closed,
        Opening,
        Ready,
        Failed,
    }

    /// <summary>履歴ストアを専用スレッドで動かし、結果をメインスレッドに返す。</summary>
    internal sealed class HistoryService : IDisposable
    {
        private readonly DataDirectory _directory;
        private readonly IClock _clock;
        private readonly MainThreadDispatcher _dispatcher;
        private BackgroundQueue _queue;
        private HistoryStore _store;

        public HistoryService(DataDirectory directory, IClock clock, MainThreadDispatcher dispatcher)
        {
            _directory = directory;
            _clock = clock;
            _dispatcher = dispatcher;
        }

        public HistoryStatus Status { get; private set; }
        /// <summary>開けなかった理由のローカライズキー。</summary>
        public string ErrorKey { get; private set; }
        /// <summary>破損を検出し、バックアップまたは空の状態から始め直した。</summary>
        public bool Recovered { get; private set; }

        /// <summary>履歴を更新した後に、画面の再読み込みのために通知する。</summary>
        public event Action Changed;

        /// <param name="verify">データベース全体の整合性も検査する。</param>
        public void Open(bool verify = true)
        {
            if (Status != HistoryStatus.Closed) return;
            Status = HistoryStatus.Opening;
            _queue = new BackgroundQueue("storage");
            _queue.Post(() =>
            {
                try
                {
                    _store = HistoryStore.Open(_directory, _clock.UtcNow, out var recovered, verify);
                    _dispatcher.Post(() =>
                    {
                        Recovered = recovered;
                        Status = HistoryStatus.Ready;
                    });
                }
                catch (HistoryUnavailableException e)
                {
                    PresenceLog.Warn("history", "制作履歴のデータベースを開けないため、記録を停止します。", e);
                    _dispatcher.Post(() =>
                    {
                        ErrorKey = e.MessageKey;
                        Status = HistoryStatus.Failed;
                    });
                }
            });
        }

        /// <summary>ストアを使う処理を順番に実行する。開けなかった場合、store は null になる。</summary>
        public void Run<T>(Func<HistoryStore, T> work, Action<T> done, Action<Exception> failed = null)
        {
            if (_queue == null) Open();
            _queue.Post(() =>
            {
                T result;
                try
                {
                    result = work(_store);
                }
                catch (Exception e) when (e is SqliteException || e is System.IO.IOException || e is UnauthorizedAccessException ||
                                          e is InvalidOperationException || e is ImportRejectedException)
                {
                    if (failed == null) PresenceLog.Warn("history:" + e.GetType().Name, "制作履歴の処理に失敗しました。", e);
                    else _dispatcher.Post(() => failed(e));
                    return;
                }
                if (done != null) _dispatcher.Post(() => done(result));
            });
        }

        /// <summary>履歴を変更する操作。終わったら画面に知らせる。</summary>
        public void Change(Action<HistoryStore> work, Action done = null, Action<Exception> failed = null)
        {
            Run(store =>
            {
                if (store == null) throw new InvalidOperationException("history is unavailable");
                work(store);
                return true;
            }, _ =>
            {
                done?.Invoke();
                Changed?.Invoke();
            }, failed);
        }

        public void NotifyChanged() => Changed?.Invoke();

        public void Close(int timeoutMs)
        {
            if (_queue == null) return;
            _queue.Post(() =>
            {
                _store?.Dispose();
                _store = null;
            });
            if (!_queue.Stop(timeoutMs)) PresenceLog.Warn("history:close", "制作履歴の書き込みが時間内に終わりませんでした。");
            _queue = null;
            Status = HistoryStatus.Closed;
        }

        public void Dispose() => Close(3000);
    }
}
