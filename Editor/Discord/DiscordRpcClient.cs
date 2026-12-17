using System;
using System.IO;
using System.Net.Sockets;
using System.Threading;

namespace Natu.Presence.Discord
{
    internal enum RpcStatus
    {
        /// <summary>接続しない設定、または共有する内容がない。</summary>
        Idle,
        /// <summary>Application ID が未設定か、形式が正しくない。</summary>
        NotConfigured,
        Connecting,
        Connected,
        /// <summary>Discord が見つからない。間隔を空けて再接続する。</summary>
        WaitingForDiscord,
        /// <summary>Application ID が拒否された。設定を変えるまで再接続しない。</summary>
        Rejected,
    }

    /// <summary>
    /// 送信の間隔を制御する。短時間の変化はまとめ、最後の内容だけを送る。
    /// Discord の資料には「20 秒に 5 回」と「15 秒に 1 回」の記述があるため、厳しいほうに合わせる。
    /// </summary>
    internal sealed class PresenceThrottle
    {
        public const long MinIntervalMs = 15_000;
        public const long SettleMs = 2000;

        private long _changedAt;
        private long? _lastSent;
        private bool _dirty;

        public void NoteChange(long now)
        {
            _dirty = true;
            _changedAt = now;
        }

        /// <summary>次に送ってよい時刻。送るものがなければ null。</summary>
        public long? DueAt
        {
            get
            {
                if (!_dirty) return null;
                return _lastSent is long last ? Math.Max(_changedAt + SettleMs, last + MinIntervalMs) : _changedAt;
            }
        }

        /// <summary>送る必要がなくなった変化を取り消す。</summary>
        public void Discard() => _dirty = false;

        public void NoteSent(long now)
        {
            _dirty = false;
            _lastSent = now;
        }

        /// <summary>接続し直した直後は、Discord 側に表示が残っていないため、最新の内容を送り直す。</summary>
        public void Resend(long now)
        {
            _dirty = true;
            _changedAt = now - SettleMs;
        }
    }

    /// <summary>
    /// Discord デスクトップアプリとのローカル通信。専用のスレッドで動き、Unity のメインスレッドを待たせない。
    /// 受信した利用者の情報は読み取らず、保存もしない。
    /// </summary>
    internal sealed class DiscordRpcClient : IDisposable
    {
        private const int HandshakeTimeoutMs = 10_000;
        private const long MaxBackoffMs = 60_000;

        private readonly IClock _clock;
        private readonly IRpcConnector _connector;
        private readonly int _processId;
        private readonly Random _random = new Random();
        private readonly AutoResetEvent _wake = new AutoResetEvent(false);
        private readonly object _lock = new object();
        private readonly Thread _thread;

        // _lock で保護する、呼び出し側からの要求
        private string _applicationId = "";
        private bool _enabled;
        private PresenceActivity _activity;
        private string _signature;
        private bool _changed;
        private bool _retryNow;
        private bool _reset;
        private bool _stopping;
        private bool _suspend;

        // 通信スレッドだけが使う
        private readonly PresenceThrottle _throttle = new PresenceThrottle();
        private IRpcTransport _transport;
        private bool _ready;
        private bool _shown;
        private long _handshakeDeadline;
        private long _nextAttempt;
        private int _failures;
        private bool _rejected;

        private volatile RpcStatus _status;
        private volatile string _lastError;
        private long _lastSentUtc;

        public DiscordRpcClient(IClock clock, IRpcConnector connector, int processId, DiscordPipeSession session = null)
        {
            _clock = clock;
            _connector = connector;
            _processId = processId;
            _thread = new Thread(Run) { IsBackground = true, Name = $"{Product.Name} discord" };
            if (session != null && (_transport = session.Resume()) != null)
            {
                _applicationId = session.ApplicationId;
                _lastSentUtc = session.LastSentUtc;
                _shown = _ready = true;
                _status = RpcStatus.Connected;
                _throttle.NoteSent(clock.Stamp - Math.Max(0, UnixTime.ToMs(clock.UtcNow) - _lastSentUtc));
            }
        }

        public RpcStatus Status => _status;
        /// <summary>Discord から返されたエラーコード、または通信エラーの種類。なければ null。</summary>
        public string LastError => _lastError;
        public DateTime? LastSentUtc
        {
            get
            {
                var ms = Interlocked.Read(ref _lastSentUtc);
                return ms == 0 ? (DateTime?)null : UnixTime.FromMs(ms);
            }
        }

        public void Start() => _thread.Start();

        /// <summary>Discord のアプリケーション ID は 17〜20 桁の数字。</summary>
        public static bool IsValidApplicationId(string value)
        {
            if (value == null || value.Length < 17 || value.Length > 20) return false;
            foreach (var c in value)
                if (c < '0' || c > '9') return false;
            return true;
        }

        public void Configure(string applicationId, bool enabled)
        {
            lock (_lock)
            {
                if (_applicationId == applicationId && _enabled == enabled) return;
                if (_applicationId != applicationId) _reset = true;
                _applicationId = applicationId;
                _enabled = enabled;
                _retryNow = true;
            }
            _wake.Set();
        }

        /// <param name="activity">null なら表示を解除する。</param>
        public void SetActivity(PresenceActivity activity)
        {
            lock (_lock)
            {
                if (ReferenceEquals(activity, _activity)) return;
                var signature = activity?.Signature;
                if (signature == _signature) return;
                _activity = activity;
                _signature = signature;
                _changed = true;
            }
            _wake.Set();
        }

        public void Reconnect()
        {
            lock (_lock) _reset = _retryNow = true;
            _wake.Set();
        }

        /// <summary>通常は表示を解除して切断する。リロード時は通信スレッドを止めてから接続を引き継ぐ。</summary>
        public void Stop(int timeoutMs = 2000, string reloadInstance = null)
        {
            lock (_lock)
            {
                if (_stopping) return;
                _suspend = reloadInstance != null && _connector is DiscordConnector;
                _stopping = true;
            }
            _wake.Set();
            if (_thread.IsAlive && !_thread.Join(timeoutMs)) return;
            if (_suspend && _transport is StreamTransport stream)
            {
                try { DiscordPipeSession.Save(reloadInstance, stream, _applicationId, _lastSentUtc); }
                finally { DropTransport(); }
            }
        }

        public void Dispose() => Stop();

        private void Run()
        {
            while (true)
            {
                string applicationId;
                bool enabled, stopping;
                PresenceActivity activity;
                lock (_lock)
                {
                    if (_changed) _throttle.NoteChange(_clock.Stamp);
                    _changed = false;
                    if (_reset)
                    {
                        CloseConnection();
                        _rejected = false;
                    }
                    if (_retryNow)
                    {
                        _failures = 0;
                        _nextAttempt = 0;
                    }
                    _reset = _retryNow = false;
                    applicationId = _applicationId;
                    enabled = _enabled;
                    activity = _activity;
                    stopping = _stopping;
                }
                if (stopping)
                {
                    if (!_suspend || !enabled || activity == null || !_ready || !_shown || _lastError != null)
                        CloseConnection();
                    return;
                }

                var wait = Timeout.Infinite;
                try
                {
                    wait = Step(applicationId, enabled, activity);
                }
                catch (Exception e) when (e is IOException || e is SocketException || e is ObjectDisposedException ||
                                          e is UnauthorizedAccessException || e is InvalidOperationException)
                {
                    _lastError = _lastError ?? e.GetType().Name;
                    Fail();
                    wait = 0;
                }
                var transport = _transport;
                // 受信確認の間も送信・停止の要求には即時に応答する。
                if (transport == null) _wake.WaitOne(wait);
                else if (transport.Activity == null) _wake.WaitOne(wait < 0 ? 200 : Math.Min(wait, 200));
                else WaitHandle.WaitAny(new[] { _wake, transport.Activity }, wait);
            }
        }

        /// <returns>次に処理するまでの待ち時間（ミリ秒）。</returns>
        private int Step(string applicationId, bool enabled, PresenceActivity activity)
        {
            if (!enabled || !IsValidApplicationId(applicationId))
            {
                CloseConnection();
                _status = enabled ? RpcStatus.NotConfigured : RpcStatus.Idle;
                return Timeout.Infinite;
            }
            if (_rejected)
            {
                _status = RpcStatus.Rejected;
                return Timeout.Infinite;
            }

            var now = _clock.Stamp;
            if (_transport == null)
            {
                if (now < _nextAttempt) return Until(_nextAttempt, now);
                _status = RpcStatus.Connecting;
                _transport = _connector.Connect();
                if (_transport == null)
                {
                    _lastError = null;
                    Fail();
                    return Until(_nextAttempt, now);
                }
                _handshakeDeadline = now + HandshakeTimeoutMs;
                _transport.Send(new RpcFrame(RpcOpcode.Handshake, RpcMessages.Handshake(applicationId)));
            }

            while (_transport != null && _transport.TryReceive(out var frame)) Handle(frame);
            if (_transport == null) return 0;
            now = _clock.Stamp;
            if (!_ready)
            {
                if (now < _handshakeDeadline) return Until(_handshakeDeadline, now);
                throw new RpcProtocolException("handshake timed out");
            }

            if (!(_throttle.DueAt is long due)) return Timeout.Infinite;
            if (activity == null && !_shown)
            {
                _throttle.Discard();
                return Timeout.Infinite;
            }
            // 非公開にする操作はすぐに反映する。
            if (activity == null) due = now;
            if (now < due) return Until(due, now);
            Send(activity);
            _throttle.NoteSent(now);
            return Timeout.Infinite;
        }

        private void Handle(RpcFrame frame)
        {
            switch (frame.Opcode)
            {
                case RpcOpcode.Ping:
                    _transport.Send(new RpcFrame(RpcOpcode.Pong, frame.Body));
                    break;
                case RpcOpcode.Close:
                    var code = ReadErrorCode(frame.Body, false);
                    _lastError = code?.ToString() ?? "closed";
                    if (code == 4000) _rejected = true; // Application ID が無効
                    Fail();
                    break;
                case RpcOpcode.Frame:
                    HandleMessage(frame.Body);
                    break;
            }
        }

        private void HandleMessage(string body)
        {
            string type;
            try
            {
                type = Json.ParseObject(body).GetString("evt");
            }
            catch (JsonFormatException)
            {
                throw new RpcProtocolException("invalid message");
            }
            if (type == "READY" && !_ready)
            {
                _ready = true;
                _failures = 0;
                _lastError = null;
                _status = RpcStatus.Connected;
                _throttle.Resend(_clock.Stamp);
            }
            else if (type == "ERROR")
            {
                // 送った内容が受け付けられなかった場合。同じ内容を送り直さず、次の変化を待つ。
                _lastError = ReadErrorCode(body, true)?.ToString() ?? "error";
            }
        }

        private static long? ReadErrorCode(string body, bool nested)
        {
            try
            {
                var map = Json.ParseObject(body);
                if (nested) map = map.GetObject("data");
                return map?.GetLong("code");
            }
            catch (JsonFormatException)
            {
                return null;
            }
        }

        private void Send(PresenceActivity activity)
        {
            if (activity == null && !_shown) return;
            _transport.Send(new RpcFrame(RpcOpcode.Frame, RpcMessages.SetActivity(activity, _processId, RpcMessages.NewNonce())));
            _shown = activity != null;
            Interlocked.Exchange(ref _lastSentUtc, UnixTime.ToMs(_clock.UtcNow));
        }

        private void Fail()
        {
            DropTransport();
            _failures = Math.Min(_failures + 1, 16);
            var delay = Math.Min(MaxBackoffMs, 1000L << Math.Min(_failures, 6));
            // 複数のエディターが同時に再接続しないように、待ち時間をずらす。
            _nextAttempt = _clock.Stamp + delay / 2 + (long)(_random.NextDouble() * delay / 2);
            _status = _rejected ? RpcStatus.Rejected : RpcStatus.WaitingForDiscord;
        }

        private void CloseConnection()
        {
            if (_transport != null && _ready)
            {
                try
                {
                    Send(null);
                    _transport.Send(new RpcFrame(RpcOpcode.Close, "{}"));
                }
                catch (Exception e) when (e is IOException || e is ObjectDisposedException || e is InvalidOperationException)
                {
                    // Discord が先に終了していれば、表示も消えている。
                }
            }
            DropTransport();
        }

        private void DropTransport()
        {
            _transport?.Dispose();
            _transport = null;
            _ready = false;
            _shown = false;
        }

        private static int Until(long target, long now) => (int)Math.Max(1, Math.Min(int.MaxValue, target - now));
    }
}
