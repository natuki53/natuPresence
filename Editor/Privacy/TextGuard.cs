using System;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Natu.Presence.Privacy
{
    /// <summary>Discord に送るすべての文字列に最後に適用する検査。</summary>
    internal static class TextGuard
    {
        // Discord の資料には 128 文字と 128 バイトの両方の記述があるため、短いほうに合わせる。
        public const int MaxTextBytes = 128;
        public const int MaxLabelBytes = 32;
        public const int MaxUrlLength = 512;

        private const string Mask = "…";

        private static readonly Regex ContentId = new Regex(
            @"\b[a-z]{2,10}_[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex AbsolutePath = new Regex(
            @"(?:\b[A-Za-z]:[\\/]|\\\\[^\\\s]+\\|(?<![\w/:.])/(?:Users|home|Volumes|mnt|media|root|tmp|var|private)/)[^\r\n""<>|]*",
            RegexOptions.CultureInvariant);

        private static readonly Regex Spaces = new Regex(@"\s+", RegexOptions.CultureInvariant);

        /// <summary>絶対パスと VRChat のコンテンツ ID を伏せ、制御文字を除き、送信できる長さに収める。空なら null。</summary>
        public static string Clean(string text, int maxBytes = MaxTextBytes)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            text = ContentId.Replace(text, Mask);
            text = AbsolutePath.Replace(text, Mask);
            var builder = new StringBuilder(text.Length);
            foreach (var c in text) builder.Append(char.IsControl(c) || c == '\u2028' || c == '\u2029' ? ' ' : c);
            text = Spaces.Replace(builder.ToString(), " ").Trim();
            if (text.Length == 0) return null;
            text = Truncate(text, maxBytes);
            // Discord は 2 文字未満を受け付けない。幅のない文字を加え、見た目を変えずに満たす。
            return text.Length == 1 ? text + "\u200b" : text;
        }

        private static string Truncate(string text, int maxBytes)
        {
            if (Encoding.UTF8.GetByteCount(text) <= maxBytes) return text;
            var limit = maxBytes - Encoding.UTF8.GetByteCount(Mask);
            var bytes = 0;
            var length = 0;
            while (length < text.Length)
            {
                var step = char.IsHighSurrogate(text[length]) && length + 1 < text.Length && char.IsLowSurrogate(text[length + 1]) ? 2 : 1;
                var size = Encoding.UTF8.GetByteCount(text.Substring(length, step));
                if (bytes + size > limit) break;
                bytes += size;
                length += step;
            }
            return text.Substring(0, length).TrimEnd() + Mask;
        }

        /// <summary>公開されたウェブサイトの https の URL だけを受け付ける。認証情報を含むもの、端末やネットワーク内を指すものは拒否する。</summary>
        public static bool TryGetLink(string value, out string url)
        {
            url = null;
            if (string.IsNullOrWhiteSpace(value) || value.Length > MaxUrlLength) return false;
            if (!Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri)) return false;
            if (uri.Scheme != Uri.UriSchemeHttps || uri.UserInfo.Length > 0 || !uri.IsDefaultPort) return false;
            var host = uri.IdnHost;
            if (IPAddress.TryParse(host.Trim('[', ']'), out _) || host.IndexOf('.') <= 0) return false;
            if (host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase) ||
                host.EndsWith(".internal", StringComparison.OrdinalIgnoreCase)) return false;
            var absolute = uri.AbsoluteUri;
            if (absolute.Length > MaxUrlLength) return false;
            url = absolute;
            return true;
        }
    }
}
