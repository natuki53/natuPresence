using System;
using System.Collections.Generic;
using UnityEngine;

namespace Natu.Presence
{
    /// <summary>同じ原因のログを繰り返さず、ホームフォルダーのパスを伏せて Console に出す。</summary>
    internal static class PresenceLog
    {
        private static readonly HashSet<string> Reported = new HashSet<string>();

        public static void Warn(string key, string message, Exception exception = null)
        {
            lock (Reported)
            {
                if (!Reported.Add(key)) return;
            }
            var detail = exception == null ? "" : $"\n{exception.GetType().Name}: {exception.Message}";
            Debug.LogWarning($"[{Product.Name}] {Redact(message + detail)}");
        }

        internal static string Redact(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (string.IsNullOrEmpty(home) || home.Length < 4) return text;
            return text.Replace(home, "~").Replace(home.Replace('\\', '/'), "~");
        }
    }
}
