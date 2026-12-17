#if UNITY_EDITOR_OSX || UNITY_EDITOR_LINUX
using System;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Natu.Presence.Discord
{
    /// <summary>
    /// Unity 2022 の Socket には既存の fd を引き取る公開コンストラクターがないため、
    /// 接続から終了まで同じ Unix ドメインソケットを所有する。非同期の読み取りは残さない。
    /// </summary>
    internal sealed class UnixSocketHandle : SafeHandleMinusOneIsInvalid
    {
        private const int UnixFamily = 1;
        private const int StreamType = 1;
        private const int Interrupted = 4;
#if UNITY_EDITOR_OSX
        private const string LibC = "libSystem.B.dylib";
        private const int SocketType = StreamType;
        private const int WouldBlock = 35;
        private const int NoSignal = 0x80000; // MSG_NOSIGNAL
        private const bool Darwin = true;
#else
        private const string LibC = "libc";
        private const int SocketType = StreamType | 0x80000 | 0x800; // SOCK_CLOEXEC | SOCK_NONBLOCK
        private const int WouldBlock = 11;
        private const int NoSignal = 0x4000;
        private const bool Darwin = false;
#endif

        internal UnixSocketHandle(IntPtr descriptor, bool ownsHandle) : base(ownsHandle) => SetHandle(descriptor);

        public static UnixSocketHandle Connect(string path)
        {
            var address = DiscordConnector.UnixAddress(path, Darwin);
            if (address == null) return null;
            int fd = socket(UnixFamily, SocketType, 0);
            if (fd < 0) return null;
            var result = new UnixSocketHandle(new IntPtr(fd), true);
            try
            {
#if UNITY_EDITOR_OSX
                const int setFd = 2, closeOnExec = 1, setFlags = 4, nonBlocking = 4;
                if (!SetFlag(fd, setFd, closeOnExec) || !SetFlag(fd, setFlags, nonBlocking)) return null;
#endif
                if (connect(fd, address, address.Length) != 0) return null;
                var connected = result;
                result = null;
                return connected;
            }
            finally { result?.Dispose(); }
        }

        /// <summary>データがまだ届いていなければ 0、切断時は例外。</summary>
        public int TryRead(byte[] buffer)
        {
            while (true)
            {
                long count = recv(this, buffer, new UIntPtr((uint)buffer.Length), 0).ToInt64();
                if (count > 0) return (int)count;
                if (count == 0) throw new EndOfStreamException("socket closed");
                int error = Marshal.GetLastWin32Error();
                if (error == WouldBlock) return 0;
                if (error != Interrupted) throw new IOException($"socket read failed ({error})");
            }
        }

        public void Send(byte[] bytes)
        {
            // 部分送信時は接続を破棄し、再接続後に最新の状態をフレームの先頭から送り直す。
            long written;
            do
            {
                written = send(this, bytes, new UIntPtr((uint)bytes.Length), NoSignal).ToInt64();
            } while (written < 0 && Marshal.GetLastWin32Error() == Interrupted);
            if (written != bytes.Length) throw new IOException("incomplete socket write");
        }

        protected override bool ReleaseHandle() => close(handle.ToInt32()) == 0;

#if UNITY_EDITOR_OSX
        // Darwin の fcntl は可変長引数。Apple Silicon では第 3 引数がスタック上、
        // Intel ではレジスター上に必要なため、両方の位置に同じ値を渡す。
        private static bool SetFlag(int fd, int command, int value) =>
            fcntl(fd, command, value, 0, 0, 0, 0, 0, value) == 0;

        [DllImport(LibC, CallingConvention = CallingConvention.Cdecl)]
        private static extern int fcntl(int fd, int command, int value, int a, int b, int c, int d, int e, long stackValue);
#endif
        [DllImport(LibC)]
        private static extern int socket(int family, int type, int protocol);
        [DllImport(LibC)]
        private static extern int connect(int fd, byte[] address, int length);
        [DllImport(LibC, SetLastError = true)]
        private static extern IntPtr recv(UnixSocketHandle fd, [Out] byte[] buffer, UIntPtr length, int flags);
        [DllImport(LibC, SetLastError = true)]
        private static extern IntPtr send(UnixSocketHandle fd, byte[] bytes, UIntPtr length, int flags);
        [DllImport(LibC)]
        private static extern int close(int fd);
    }
}
#endif
