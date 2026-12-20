using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Natu.Presence.Chatbox
{
    /// <summary>Unity のビルド中やバックグラウンド動作中も短いキー操作を拾う。タイマーから Unity API は呼ばない。</summary>
    internal sealed class ChatboxKeyMonitor : IDisposable
    {
        private readonly object _gate = new object();
        private readonly ChatboxPause _pause;
        private readonly Func<ChatboxKeys> _read;
        private Timer _timer;
        private bool _enabled;

        public ChatboxKeyMonitor(ChatboxPause pause, Func<ChatboxKeys> read = null)
        {
            _pause = pause;
            _read = read;
#if UNITY_EDITOR_WIN
            if (_read == null) _read = new DesktopChatKeys().Read;
#endif
        }

        public bool Supported => _read != null;

        public void SetActive(bool enabled)
        {
            if (_read == null) return;
            lock (_gate)
            {
                if (enabled == _enabled) return;
                _enabled = enabled;
                if (enabled)
                {
                    if (_timer == null) _timer = new Timer(Poll, null, Timeout.Infinite, Timeout.Infinite);
                    _timer.Change(0, Timeout.Infinite);
                }
                else _timer?.Change(Timeout.Infinite, Timeout.Infinite);
            }
        }

        private void Poll(object state)
        {
            lock (_gate)
            {
                if (!_enabled) return;
                ChatboxKeys keys;
                try { keys = _read(); }
                catch (Exception e) when (e is DllNotFoundException || e is EntryPointNotFoundException ||
                                          e is System.Security.SecurityException || e is NotSupportedException)
                {
                    // Windows API が使えない環境でタイマーの例外をエディターに伝播させない。
                    return;
                }
                _pause.Update(keys);
                // 前面が VRChat でない間はキーに触れず、ウィンドウの切り替えだけを低頻度で確認する。
                _timer.Change(keys == ChatboxKeys.Outside ? 50 : 10, Timeout.Infinite);
            }
        }

        public void Dispose()
        {
            lock (_gate)
            {
                _enabled = false;
                _timer?.Dispose();
                _timer = null;
            }
        }
    }

#if UNITY_EDITOR_WIN
    internal sealed class DesktopChatKeys
    {
        private IntPtr _window;
        private uint _pid;
        private bool _isVRChat;

        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);

        public ChatboxKeys Read()
        {
            var window = GetForegroundWindow();
            if (window == IntPtr.Zero || GetWindowThreadProcessId(window, out var pid) == 0) return ChatboxKeys.Outside;
            if (window != _window || pid != _pid)
            {
                _window = window;
                _pid = pid;
                _isVRChat = IsVRChat(pid);
            }
            if (!_isVRChat || window != GetForegroundWindow()) return ChatboxKeys.Outside;

            // 上位ビット（現在の押下状態）だけを使う。別アプリでの過去の押下は対象外。
            var keys = ChatboxKeys.None;
            if (GetAsyncKeyState(0x59) < 0) keys |= ChatboxKeys.Y;
            if (GetAsyncKeyState(0x0D) < 0) keys |= ChatboxKeys.Enter;
            if (GetAsyncKeyState(0x1B) < 0) keys |= ChatboxKeys.Escape;
            return window == GetForegroundWindow() ? keys : ChatboxKeys.Outside;
        }

        private const uint QueryLimitedInformation = 0x1000;
        [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "QueryFullProcessImageNameW", ExactSpelling = true)]
        private static extern bool QueryImageName(IntPtr process, uint flags, StringBuilder path, ref int size);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);

        private static bool IsVRChat(uint pid)
        {
            // 実行ファイル名の照合だけに使い、VRChat のメモリへのアクセス権は要求しない。
            var process = OpenProcess(QueryLimitedInformation, false, pid);
            if (process == IntPtr.Zero) return false;
            try
            {
                var path = new StringBuilder(1024);
                var size = path.Capacity;
                return QueryImageName(process, 0, path, ref size) &&
                       path.ToString().EndsWith(@"\VRChat.exe", StringComparison.OrdinalIgnoreCase);
            }
            finally { CloseHandle(process); }
        }
    }
#endif
}
