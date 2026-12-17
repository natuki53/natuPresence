using System;
using System.IO;
using UnityEditor;
#if UNITY_EDITOR_WIN
using System.IO.Pipes;
using ConnectionHandle = Microsoft.Win32.SafeHandles.SafePipeHandle;
#else
using ConnectionHandle = Natu.Presence.Discord.UnixSocketHandle;
#endif

namespace Natu.Presence.Discord
{
    /// <summary>
    /// 名前付きパイプまたは Unix ドメインソケットを同じ Unity プロセス内の次のドメインに渡す。
    /// SessionState を操作するのはメインスレッドだけ。表示内容や受信データは保存しない。
    /// </summary>
    internal sealed class DiscordPipeSession : IDisposable
    {
        private const string KeyPrefix = Product.Name + ".discordPipe.";
        private ConnectionHandle _handle;
        public readonly string ApplicationId;
        public readonly long LastSentUtc;

        private DiscordPipeSession(ConnectionHandle handle, string applicationId, long lastSentUtc)
        {
            _handle = handle;
            ApplicationId = applicationId;
            LastSentUtc = lastSentUtc;
        }

        // 通信スレッドの終了後、読み書きが残っていない接続だけを引き継ぐ。
        public static void Save(string instanceId, StreamTransport transport, string applicationId, long lastSentUtc)
        {
            var handle = transport.IdleHandle;
            if (handle == null || handle.IsInvalid || handle.IsClosed) return;
            var key = KeyPrefix + instanceId;
            if (SessionState.GetString(key, "") != "") return;

            SessionState.SetString(key, $"{handle.DangerousGetHandle().ToInt64()}:{applicationId}:{lastSentUtc}");
            // 古いストリームの Dispose で OS 側の接続を閉じない。
            handle.SetHandleAsInvalid();
        }

        public static DiscordPipeSession Take(string instanceId)
        {
            var key = KeyPrefix + instanceId;
            var state = SessionState.GetString(key, "");
            if (state == "") return null;
            SessionState.EraseString(key);
            var parts = state.Split(':');
            if (parts.Length != 3 || !long.TryParse(parts[0], out var raw) || raw < 0) return null;
#if !UNITY_EDITOR_WIN
            if (raw > int.MaxValue) return null;
#endif
            var handle = new ConnectionHandle(new IntPtr(raw), true);
            if (DiscordRpcClient.IsValidApplicationId(parts[1]) && long.TryParse(parts[2], out var sent))
                return new DiscordPipeSession(handle, parts[1], sent);
            handle.Dispose();
            return null;
        }

        public StreamTransport Resume()
        {
            if (_handle == null) return null;
            try
            {
#if UNITY_EDITOR_WIN
                var stream = new NamedPipeClientStream(PipeDirection.InOut, false, true, _handle);
#else
                var stream = _handle;
#endif
                _handle = null; // 以後はストリームが所有する。
                return new StreamTransport(stream);
            }
            catch (Exception e) when (e is IOException || e is ArgumentException || e is InvalidOperationException ||
                                       e is UnauthorizedAccessException || e is NotSupportedException)
            {
                PresenceLog.Warn("discord.resume", "Discord の接続を引き継げないため、再接続します。", e);
                Dispose();
                return null;
            }
        }

        public void Dispose()
        {
            _handle?.Dispose();
            _handle = null;
        }
    }
}
