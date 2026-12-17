using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
#if UNITY_EDITOR_WIN
using System.IO.Pipes;
using Microsoft.Win32.SafeHandles;
#endif

namespace Natu.Presence.Discord
{
    internal enum RpcOpcode
    {
        Handshake = 0,
        Frame = 1,
        Close = 2,
        Ping = 3,
        Pong = 4,
    }

    internal readonly struct RpcFrame
    {
        public readonly RpcOpcode Opcode;
        public readonly string Body;

        public RpcFrame(RpcOpcode opcode, string body)
        {
            Opcode = opcode;
            Body = body;
        }

        /// <summary>ヘッダーと本文を分けて書き込むと Discord が切断するため、1 つの配列にまとめる。</summary>
        public byte[] Encode()
        {
            var length = Encoding.UTF8.GetByteCount(Body);
            var bytes = new byte[8 + length];
            WriteInt(bytes, 0, (int)Opcode);
            WriteInt(bytes, 4, length);
            Encoding.UTF8.GetBytes(Body, 0, Body.Length, bytes, 8);
            return bytes;
        }

        private static void WriteInt(byte[] bytes, int offset, int value)
        {
            for (var i = 0; i < 4; i++) bytes[offset + i] = (byte)(value >> (8 * i));
        }
    }

    internal sealed class RpcProtocolException : IOException
    {
        public RpcProtocolException(string message) : base(message) { }
    }

    /// <summary>受信したバイト列をフレームに分ける。長さや種類が不正なら例外にして接続を閉じさせる。</summary>
    internal sealed class RpcFrameDecoder
    {
        public const int MaxBodyBytes = 64 * 1024;

        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);

        private byte[] _buffer = new byte[4096];
        private int _count;

        public bool IsEmpty => _count == 0;

        public void Append(byte[] bytes, int count)
        {
            if (_count + count > _buffer.Length) Array.Resize(ref _buffer, Math.Max(_buffer.Length * 2, _count + count));
            Buffer.BlockCopy(bytes, 0, _buffer, _count, count);
            _count += count;
        }

        public bool TryTake(out RpcFrame frame)
        {
            frame = default;
            if (_count < 8) return false;
            var opcode = BitConverter.IsLittleEndian ? BitConverter.ToInt32(_buffer, 0) : throw new PlatformNotSupportedException();
            var length = BitConverter.ToInt32(_buffer, 4);
            if (opcode < 0 || opcode > 4) throw new RpcProtocolException("unknown opcode");
            if (length < 0 || length > MaxBodyBytes) throw new RpcProtocolException("invalid frame length");
            if (_count < 8 + length) return false;
            string body;
            try
            {
                body = StrictUtf8.GetString(_buffer, 8, length);
            }
            catch (ArgumentException)
            {
                throw new RpcProtocolException("frame is not UTF-8");
            }
            _count -= 8 + length;
            Buffer.BlockCopy(_buffer, 8 + length, _buffer, 0, _count);
            frame = new RpcFrame((RpcOpcode)opcode, body);
            return true;
        }
    }

    internal interface IRpcTransport : IDisposable
    {
        /// <summary>受信・切断時のシグナル。通信スレッドから定期的に確認する場合は null。</summary>
        WaitHandle Activity { get; }
        void Send(RpcFrame frame);
        /// <summary>待たずに 1 件取り出す。切断されていれば IOException。</summary>
        bool TryReceive(out RpcFrame frame);
    }

    internal interface IRpcConnector
    {
        /// <returns>Discord が起動していなければ null。</returns>
        IRpcTransport Connect();
    }

    /// <summary>読み書きは通信スレッドだけで行い、リロード時に非同期の受信を残さない。</summary>
    internal sealed class StreamTransport : IRpcTransport
    {
        private readonly byte[] _chunk = new byte[4096];
        private readonly RpcFrameDecoder _decoder = new RpcFrameDecoder();

        public WaitHandle Activity => null;
        internal SafeHandle IdleHandle => _decoder.IsEmpty ? ConnectionHandle : null;

        public bool TryReceive(out RpcFrame frame)
        {
            while (!_decoder.TryTake(out frame))
            {
                var count = TryRead();
                if (count == 0) return false;
                _decoder.Append(_chunk, count);
            }
            return true;
        }

#if UNITY_EDITOR_WIN
        private readonly NamedPipeClientStream _pipe;
        private SafeHandle ConnectionHandle => _pipe.SafePipeHandle;
        public StreamTransport(NamedPipeClientStream pipe) => _pipe = pipe;
        public void Dispose() => _pipe.Dispose();

        public void Send(RpcFrame frame)
        {
            var bytes = frame.Encode();
            try
            {
                if (!_pipe.WriteAsync(bytes, 0, bytes.Length).Wait(3000)) throw new IOException("write timed out");
            }
            catch (AggregateException e)
            {
                throw new IOException("write failed", e.InnerException);
            }
        }

        private int TryRead()
        {
            if (!PeekNamedPipe(_pipe.SafePipeHandle, IntPtr.Zero, 0, IntPtr.Zero, out var available, IntPtr.Zero))
                throw new EndOfStreamException("pipe disconnected");
            if (available == 0) return 0;
            var count = _pipe.Read(_chunk, 0, (int)Math.Min(available, _chunk.Length));
            if (count <= 0) throw new EndOfStreamException("pipe closed");
            return count;
        }

        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool PeekNamedPipe(SafePipeHandle pipe, IntPtr buffer, uint size, IntPtr read,
            out uint available, IntPtr remaining);
#else
        private readonly UnixSocketHandle _socket;
        private SafeHandle ConnectionHandle => _socket;
        public StreamTransport(UnixSocketHandle socket) => _socket = socket;
        public void Dispose() => _socket.Dispose();
        public void Send(RpcFrame frame) => _socket.Send(frame.Encode());
        private int TryRead() => _socket.TryRead(_chunk);
#endif
    }

    /// <summary>起動中の Discord デスクトップアプリを探して接続する。</summary>
    internal sealed class DiscordConnector : IRpcConnector
    {
        private const int EndpointCount = 10;

        private readonly string _pipeName;

        public DiscordConnector(string pipeName = "discord-ipc-") => _pipeName = pipeName;

        public IRpcTransport Connect()
        {
            for (var i = 0; i < EndpointCount; i++)
            {
#if UNITY_EDITOR_WIN
                var stream = ConnectPipe(_pipeName + i);
                if (stream != null) return new StreamTransport(stream);
#else
                foreach (var directory in SocketDirectories(Environment.GetEnvironmentVariable))
                {
                    var stream = UnixSocketHandle.Connect(Path.Combine(directory, _pipeName + i));
                    if (stream != null) return new StreamTransport(stream);
                }
#endif
            }
            return null;
        }

#if UNITY_EDITOR_WIN
        private const int ErrorFileNotFound = 2;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool WaitNamedPipeW(string name, uint timeoutMs);

        /// <summary>
        /// 存在しないパイプへの接続は待ち時間が発生するため、先に有無を確認する。
        /// File.Exists はパイプを実際に開いてしまい、Discord に余分な接続が届くので使わない。
        /// </summary>
        private static bool PipeExists(string name) =>
            WaitNamedPipeW(@"\\.\pipe\" + name, 1) || Marshal.GetLastWin32Error() != ErrorFileNotFound;

        private static NamedPipeClientStream ConnectPipe(string name)
        {
            if (!PipeExists(name)) return null;
            // 非同期ハンドルは旧ドメインのスレッドプールに結び付くため再利用できない。
            var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.None);
            try
            {
                pipe.Connect(500);
                return pipe;
            }
            catch (Exception e) when (e is IOException || e is TimeoutException || e is UnauthorizedAccessException ||
                                      e is System.ComponentModel.Win32Exception)
            {
                pipe.Dispose();
                return null;
            }
        }
#endif

        /// <summary>
        /// 公式の資料にある環境変数の順に探す。Linux では、Flatpak と Snap で使われる場所も互換のために調べる。
        /// </summary>
        internal static IEnumerable<string> SocketDirectories(Func<string, string> variable)
        {
            var root = "/tmp";
            foreach (var name in new[] { "XDG_RUNTIME_DIR", "TMPDIR", "TMP", "TEMP" })
            {
                var value = variable(name);
                if (string.IsNullOrEmpty(value)) continue;
                root = value;
                break;
            }
            yield return root;
#if UNITY_EDITOR_LINUX
            yield return Path.Combine(root, "app", "com.discordapp.Discord");
            yield return Path.Combine(root, "snap.discord");
#endif
        }

        /// <summary>sockaddr_un。macOS では先頭にアドレス長が入り、パスの上限も異なる。</summary>
        internal static byte[] UnixAddress(string path, bool darwin)
        {
            var bytes = Encoding.UTF8.GetBytes(path);
            if (bytes.Length >= (darwin ? 104 : 108) || path.IndexOf('\0') >= 0) return null;
            var address = new byte[2 + bytes.Length + 1];
            if (darwin) address[0] = (byte)address.Length;
            address[darwin || !BitConverter.IsLittleEndian ? 1 : 0] = 1; // AF_UNIX
            Buffer.BlockCopy(bytes, 0, address, 2, bytes.Length);
            return address;
        }
    }
}
