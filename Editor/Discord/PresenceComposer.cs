using System.Collections.Generic;
using System.Linq;
using Natu.Presence.Localization;
using Natu.Presence.Privacy;
using Natu.Presence.Settings;

namespace Natu.Presence.Discord
{
    /// <summary>公開してよい情報だけから表示内容を作る。</summary>
    internal static class PresenceComposer
    {
        private const string Separator = " · ";

        /// <returns>共有を停止する設定なら null。</returns>
        public static PresenceActivity Compose(in EditorSnapshot snapshot, ISettingsView settings, Localizer text)
        {
            var context = PublicContext.Create(snapshot, settings);
            if (context == null) return null;

            string Describe(PublicContext c, string name) =>
                name == "platform" ? PlatformName(c.Platform, text) : text.Get("activity." + c.Activity);

            var name = context.ApplicationName;
            if (name != null && context.Platform != PlatformKind.Unknown && context.Platform != PlatformKind.Other)
            {
                var target = context.Platform == PlatformKind.MacOS ? "Mac" : PlatformName(context.Platform, text);
                name = $"{name} ({target})";
            }

            var activity = new PresenceActivity
            {
                ApplicationName = TextGuard.Clean(name),
                StartedUtcMs = context.StartedUtc,
                LargeImage = ImageName(settings, "main"),
                LargeText = TextGuard.Clean(Versions(context) ?? name ?? Product.Name),
                SmallImage = ImageName(settings, SmallImage(context.Activity)),
            };
            if (activity.SmallImage != null) activity.SmallText = TextGuard.Clean(Describe(context, "activity"));

            var normal = settings.Get(SettingKeys.Privacy) == PrivacyMode.Normal;
            var custom = normal && settings.Get(SettingKeys.Mode) == PresenceMode.Custom && settings.Get(SettingKeys.ShowCustomText);
            if (custom)
            {
                activity.Details = TextGuard.Clean(context.Expand(settings.Get(SettingKeys.CustomDetails), Describe));
                activity.State = TextGuard.Clean(context.Expand(settings.Get(SettingKeys.CustomState), Describe));
            }
            if (activity.Details == null) activity.Details = TextGuard.Clean(Describe(context, "activity"));
            if (!custom)
            {
                var project = context.Project?.Trim();
                // 独自のアプリ名は上書きせず、従来どおり下の行にビルドターゲットを表示する。
                var platform = name == null ? Describe(context, "platform") : null;
                var parts = new[] { project, context.Avatar, context.World, context.Scene, context.Object, platform };
                var fields = parts.Where(p => !string.IsNullOrWhiteSpace(p)).Distinct()
                    .Select(p => p == project ? text.Format("presence.project", p) : p);
                activity.State = TextGuard.Clean(string.Join(Separator, fields));
            }
            if (normal && settings.Get(SettingKeys.ShowLinks))
            {
                AddLink(activity.Buttons, settings.Get(SettingKeys.LinkLabel1), settings.Get(SettingKeys.LinkUrl1));
                AddLink(activity.Buttons, settings.Get(SettingKeys.LinkLabel2), settings.Get(SettingKeys.LinkUrl2));
            }
            return activity;
        }

        private static string PlatformName(PlatformKind platform, Localizer text) =>
            platform == PlatformKind.Unknown ? null : text.Get("platform." + platform);

        private static string Versions(PublicContext context)
        {
            var parts = new List<string>();
            if (!string.IsNullOrEmpty(context.Unity)) parts.Add("Unity " + context.Unity);
            if (!string.IsNullOrEmpty(context.Sdk)) parts.Add("VRChat SDK " + context.Sdk);
            return parts.Count == 0 ? null : string.Join(Separator, parts);
        }

        private static void AddLink(List<KeyValuePair<string, string>> buttons, string label, string url)
        {
            label = TextGuard.Clean(label, TextGuard.MaxLabelBytes);
            if (label != null && TextGuard.TryGetLink(url, out var link)) buttons.Add(new KeyValuePair<string, string>(label, link));
        }

        /// <summary>Discord に登録した画像のキー。docs/discord-assets~ のファイル名から拡張子を除いたもの。</summary>
        private static string ImageName(ISettingsView settings, string image) =>
            image == null ? null : settings.Get(SettingKeys.Icons).ToString().ToLowerInvariant() + "_" + image;

        private static string SmallImage(ActivityKind kind)
        {
            switch (kind)
            {
                case ActivityKind.Uploading: return "upload";
                case ActivityKind.Testing:
                case ActivityKind.TestPaused: return "test";
                case ActivityKind.Away:
                case ActivityKind.Waiting: return "idle";
                case ActivityKind.GeneralEditing: return null;
                default: return ActivityKinds.IsOperation(kind) ? "build" : "edit";
            }
        }
    }
}
