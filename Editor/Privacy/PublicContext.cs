using System;
using System.Text.RegularExpressions;
using Natu.Presence.Detection;
using Natu.Presence.Settings;

namespace Natu.Presence.Privacy
{
    /// <summary>エディターの現在の状態。非公開の情報を含むため、送信側には直接渡さない。</summary>
    internal struct EditorSnapshot
    {
        public ActivitySignal Activity;
        public ProjectKind Kind;
        public PlatformKind Platform;
        public string ProjectName;
        public string AvatarName;
        public string WorldName;
        public string SceneName;
        public string ObjectName;
        public string UnityVersion;
        public string SdkVersion;
        public long SessionStartedUtc;

        public bool SameAs(in EditorSnapshot other) =>
            Activity.Kind == other.Activity.Kind && Activity.Confidence == other.Activity.Confidence && Kind == other.Kind && Platform == other.Platform &&
            ProjectName == other.ProjectName && AvatarName == other.AvatarName && WorldName == other.WorldName && SceneName == other.SceneName &&
            ObjectName == other.ObjectName && UnityVersion == other.UnityVersion && SdkVersion == other.SdkVersion &&
            SessionStartedUtc == other.SessionStartedUtc;
    }

    /// <summary>
    /// 公開してよいと設定された情報だけを取り出したもの。
    /// 表示文やテンプレートはこの型からしか作れないため、非公開の情報がカスタム文章を通して漏れることはない。
    /// </summary>
    internal sealed class PublicContext
    {
        private static readonly Regex Placeholder = new Regex(@"\{([a-z]+)\}", RegexOptions.CultureInvariant);

        public ActivityKind Activity { get; private set; }
        public string ApplicationName { get; private set; }
        public ProjectKind Kind { get; private set; }
        public PlatformKind Platform { get; private set; }
        public string Project { get; private set; }
        public string Avatar { get; private set; }
        public string World { get; private set; }
        public string Scene { get; private set; }
        public string Object { get; private set; }
        public string Unity { get; private set; }
        public string Sdk { get; private set; }
        public long? StartedUtc { get; private set; }

        private PublicContext() { }

        /// <returns>何も公開しない設定なら null。</returns>
        public static PublicContext Create(in EditorSnapshot snapshot, ISettingsView settings)
        {
            var context = SharedActivity(snapshot, settings);
            if (context == null) return null;
            // 独自のアプリを使う場合は Discord に登録された名前に任せる。
            context.ApplicationName = settings.Get(SettingKeys.ApplicationId) == "" ? "Unity" : null;
            if (settings.Get(SettingKeys.Privacy) == PrivacyMode.GenericOnly ||
                settings.Get(SettingKeys.Mode) == PresenceMode.Simple) return context;

            var kind = context.Kind;
            if (settings.Get(SettingKeys.ShowPlatform)) context.Platform = snapshot.Platform;
            if (settings.Get(SettingKeys.ShowProjectName)) context.Project = snapshot.ProjectName;
            if (settings.Get(SettingKeys.ShowAvatarName) && kind != ProjectKind.World) context.Avatar = snapshot.AvatarName;
            if (settings.Get(SettingKeys.ShowWorldName) && kind != ProjectKind.Avatar) context.World = snapshot.WorldName;
            if (settings.Get(SettingKeys.ShowSceneName)) context.Scene = snapshot.SceneName;
            if (settings.Get(SettingKeys.ShowObjectName)) context.Object = snapshot.ObjectName;
            if (settings.Get(SettingKeys.ShowUnityVersion)) context.Unity = snapshot.UnityVersion;
            if (settings.Get(SettingKeys.ShowSdkVersion)) context.Sdk = snapshot.SdkVersion;
            return context;
        }

        /// <summary>VRChat には共通項目だけを渡す。Discord の公開名や自由入力は含めない。</summary>
        public static PublicContext CreateForChatbox(in EditorSnapshot snapshot, ISettingsView settings) =>
            SharedActivity(snapshot, settings);

        private static PublicContext SharedActivity(in EditorSnapshot snapshot, ISettingsView settings)
        {
            var privacy = settings.Get(SettingKeys.Privacy);
            if (privacy == PrivacyMode.Stopped) return null;
            if (privacy == PrivacyMode.GenericOnly) return new PublicContext { Activity = ActivityKind.GeneralEditing };

            var kind = ApplyWorkMode(snapshot.Kind, settings.Get(SettingKeys.Work));
            var detailed = settings.Get(SettingKeys.ShowActivity) && settings.Get(SettingKeys.AutoDetect) &&
                           settings.Get(SettingKeys.Mode) != PresenceMode.Simple && snapshot.Activity.Confidence >= Confidence.Inferred;
            var context = new PublicContext
            {
                Kind = kind,
                Activity = detailed ? snapshot.Activity.Kind : ActivityKinds.GenericFor(kind),
            };
            if (settings.Get(SettingKeys.ShowElapsed)) context.StartedUtc = snapshot.SessionStartedUtc;
            return context;
        }

        internal static ProjectKind ApplyWorkMode(ProjectKind detected, WorkMode mode)
        {
            switch (mode)
            {
                case WorkMode.Avatar: return ProjectKind.Avatar;
                case WorkMode.World: return ProjectKind.World;
                default: return detected;
            }
        }

        /// <summary>テンプレートを展開する。公開しない項目は空になり、それによって余った区切り記号も取り除く。</summary>
        public string Expand(string template, Func<PublicContext, string, string> describe)
        {
            if (string.IsNullOrWhiteSpace(template)) return null;
            var missing = false;
            var text = Placeholder.Replace(template, match =>
            {
                var value = Value(match.Groups[1].Value, describe, out var known);
                if (!known) return match.Value;
                missing |= string.IsNullOrEmpty(value);
                return value ?? "";
            });
            return missing ? Regex.Replace(Regex.Replace(text, @"(?:\s*[|/·・:：-]\s*){2,}", " · "), @"^[\s|/·・:：-]+|[\s|/·・:：-]+$", "") : text;
        }

        private string Value(string name, Func<PublicContext, string, string> describe, out bool known)
        {
            known = true;
            switch (name)
            {
                case "project": return Project;
                case "avatar": return Avatar;
                case "world": return World;
                case "scene": return Scene;
                case "object": return Object;
                case "unity": return Unity;
                case "sdk": return Sdk;
                case "activity":
                case "platform": return describe(this, name);
                default:
                    known = false;
                    return null;
            }
        }
    }
}
