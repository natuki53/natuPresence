using System.Linq;
using Natu.Presence.Localization;
using Natu.Presence.Privacy;
using Natu.Presence.Settings;

namespace Natu.Presence.Chatbox
{
    /// <summary>作業の種類と経過時間だけで、プレビューと OSC 送信に共通の表示文を作る。</summary>
    internal static class ChatboxComposer
    {
        public static string Compose(PublicContext context, ChatboxPreset preset, Localizer text, long nowUtcMs)
        {
            if (context == null) return null;

            var avatar = context.Kind == ProjectKind.Avatar;
            var world = context.Kind == ProjectKind.World;
            var work = avatar || world ? text.Get("chatbox.work." + context.Kind) : text.Get("activity.None");
            var detail = Detail(context.Activity, text);
            var time = context.StartedUtc is long start ? Elapsed(preset, start, nowUtcMs) : null;

            // Cute の飾りは残し、他のプリセットは半角記号と横線で組み立てる。
            switch (preset)
            {
                case ChatboxPreset.Minimal:
                    return Lines(work, detail, time == null ? "Unity" : "Unity  /  " + time);
                case ChatboxPreset.Elegant:
                    const string border = "────  +  ────";
                    return Lines(border, work, detail, time, border);
                case ChatboxPreset.Cute:
                    var action = avatar || world ? text.Get("chatbox.cute." + context.Kind) : work;
                    var subject = avatar || world ? text.Get("kind." + context.Kind) : "Unity";
                    return Lines($"꒰ঌ  {action}  ໒꒱", "♡  " + subject, detail, time == null ? null : $"୨୧  {time}  ୨୧");
                case ChatboxPreset.Compact:
                    return Lines(work + (time == null ? "" : " | " + time), detail);
                case ChatboxPreset.Cyber:
                    var mode = avatar || world ? text.Get("chatbox.cyber." + context.Kind) : work.ToUpperInvariant();
                    return Lines(text.Get("chatbox.cyber.header"), mode, detail == null ? null : "> " + detail, time == null ? null : "[ " + time + " ]");
                default:
                    return Lines("────  UNITY  ────", work, detail, time);
            }
        }

        private static string Detail(ActivityKind activity, Localizer text)
        {
            // 大まかな作業内容はすでに見出しにあるので繰り返さない。
            switch (activity)
            {
                case ActivityKind.None:
                case ActivityKind.GeneralEditing:
                case ActivityKind.AvatarEditing:
                case ActivityKind.WorldEditing:
                    return null;
                default:
                    return text.Get("activity." + activity);
            }
        }

        private static string Elapsed(ChatboxPreset preset, long start, long now)
        {
            var seconds = now > start ? (now - start) / 1000 : 0;
            var h = seconds / 3600;
            var m = seconds / 60 % 60;
            var s = seconds % 60;
            switch (preset)
            {
                case ChatboxPreset.Elegant: return $"{h:00}h {m:00}m {s:00}s";
                case ChatboxPreset.Cute: return $"{h}h {m:00}m";
                default: return $"{h:00}:{m:00}:{s:00}";
            }
        }

        private static string Lines(params string[] lines) => string.Join("\n", lines.Where(line => line != null));
    }
}
