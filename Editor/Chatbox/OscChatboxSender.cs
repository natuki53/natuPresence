using System;
using System.Net;
using System.Net.Sockets;
using System.Security;
using System.Text;

namespace Natu.Presence.Chatbox
{
    internal interface IChatboxSender
    {
        /// <returns>UDP の送信に成功したか。VRChat での受信や表示までは確認できない。</returns>
        bool TrySend(string message);
    }

    /// <summary>同じ PC の VRChat にだけ、通知音なしでチャットボックスの本文を送る。</summary>
    internal sealed class OscChatboxSender : IChatboxSender
    {
        public const int MaxCharacters = 144;
        public const int MaxLines = 9;

        // OSC の文字列は終端の NUL を含めて 4 バイトの倍数にする。
        // s は本文、T（即時送信）と F（通知音なし）は型タグだけで値を表す。
        private static readonly byte[] Header = Encoding.ASCII.GetBytes("/chatbox/input\0\0,sTF\0\0\0\0");
        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);
        private readonly IPEndPoint _destination;

        public OscChatboxSender() : this(9000) { }

        // テストでは受信用の一時ポートを指定する。
        internal OscChatboxSender(int port) => _destination = new IPEndPoint(IPAddress.Loopback, port);

        public bool TrySend(string message)
        {
            if (message == null || message.Length > MaxCharacters || string.IsNullOrWhiteSpace(message)) return false;
            var lines = 1;
            foreach (var c in message)
            {
                if (c == '\n')
                {
                    if (++lines > MaxLines) return false;
                }
                else if (char.IsControl(c) || c == '\u2028' || c == '\u2029') return false;
            }

            try
            {
                var length = StrictUtf8.GetByteCount(message);
                var packet = new byte[Header.Length + length + (4 - length % 4)];
                Header.CopyTo(packet, 0);
                StrictUtf8.GetBytes(message, 0, message.Length, packet, Header.Length);
                using (var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
                {
                    // すぐ送れない場合は待たずに破棄する。リロード後に古い内容が送られるのも防ぐ。
                    socket.Blocking = false;
                    return socket.SendTo(packet, _destination) == packet.Length;
                }
            }
            catch (Exception e) when (e is EncoderFallbackException || e is SocketException ||
                                      e is SecurityException || e is NotSupportedException)
            {
                return false;
            }
        }
    }
}
