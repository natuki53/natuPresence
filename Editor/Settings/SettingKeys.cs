using System;

namespace Natu.Presence.Settings
{
    internal enum ChatboxPreset { Modern, Minimal, Elegant, Cute, Compact, Cyber }

    internal enum ChatboxMode { OnChange, Periodic, Manual }

    internal enum PresenceMode
    {
        /// <summary>検知した作業内容を表示する。</summary>
        Detailed,
        /// <summary>アバター改変中・ワールド制作中など、大まかな内容だけを表示する。</summary>
        Simple,
        /// <summary>利用者が書いた文章を表示する。</summary>
        Custom,
    }

    internal enum PrivacyMode
    {
        /// <summary>公開情報の設定に従う。</summary>
        Normal,
        /// <summary>制作中であることだけを表示する。</summary>
        GenericOnly,
        /// <summary>何も送信しない。</summary>
        Stopped,
    }

    /// <summary>Discord に表示する画像の絵柄。名前を小文字にしたものが、登録する画像の名前の先頭に付く。</summary>
    internal enum IconStyle
    {
        Simple,
        Cute,
        Cool,
    }

    internal enum WorkMode
    {
        Auto,
        Avatar,
        World,
    }

    internal enum DisplayLanguage
    {
        /// <summary>OS の言語に合わせる。</summary>
        Auto,
        Japanese,
        English,
    }

    internal abstract class SettingKey
    {
        public string Name { get; }
        /// <summary>プロジェクトごとに上書きできるか。</summary>
        public bool ProjectScoped { get; }

        protected SettingKey(string name, bool projectScoped)
        {
            Name = name;
            ProjectScoped = projectScoped;
        }
    }

    /// <summary>設定項目の名前・既定値・保存形式。読み込んだ値が不正なら既定値を使う。</summary>
    internal sealed class SettingKey<T> : SettingKey
    {
        private readonly Func<T, T> _normalize;

        public T Default { get; }

        public SettingKey(string name, T defaultValue, bool projectScoped = false, Func<T, T> normalize = null) : base(name, projectScoped)
        {
            Default = defaultValue;
            _normalize = normalize;
        }

        public object ToStored(T value)
        {
            if (_normalize != null) value = _normalize(value);
            return value is Enum ? value.ToString() : (object)value;
        }

        public bool TryRead(object stored, out T value)
        {
            value = Default;
            if (typeof(T).IsEnum)
            {
                if (!(stored is string name) || !Enum.IsDefined(typeof(T), name)) return false;
                value = (T)Enum.Parse(typeof(T), name);
            }
            else if (typeof(T) == typeof(int))
            {
                if (stored is int i) value = (T)(object)i;
                else if (stored is long l && l >= int.MinValue && l <= int.MaxValue) value = (T)(object)(int)l;
                else return false;
            }
            else if (stored is T typed) value = typed;
            else return false;
            if (_normalize != null) value = _normalize(value);
            return true;
        }
    }

    internal static class SettingKeys
    {
        public const int CurrentConsentVersion = 1;

        // 同意。ConsentVersion が現在の版に満たない間は、送信も記録もしない。
        public static readonly SettingKey<int> ConsentVersion = new SettingKey<int>("consent.version", 0);
        public static readonly SettingKey<bool> ConsentPresence = new SettingKey<bool>("consent.presence", false);
        public static readonly SettingKey<bool> ConsentTracking = new SettingKey<bool>("consent.tracking", false);
        public static readonly SettingKey<bool> ConsentChatbox = new SettingKey<bool>("consent.chatbox", false);

        // VRChat のチャットボックス。表示内容は Presence の共通設定から決める。
        public static readonly SettingKey<ChatboxPreset> ChatboxDesign = new SettingKey<ChatboxPreset>("chatbox.preset", ChatboxPreset.Modern);
        public static readonly SettingKey<ChatboxMode> ChatboxSending = new SettingKey<ChatboxMode>("chatbox.mode", ChatboxMode.Periodic);
        public const int MinChatboxSeconds = 1, MaxChatboxSeconds = 30;
        public static readonly SettingKey<int> ChatboxIntervalSeconds = new SettingKey<int>("chatbox.intervalSeconds", 5,
            normalize: seconds => Math.Max(MinChatboxSeconds, Math.Min(MaxChatboxSeconds, seconds)));

        // 表示言語
        public static readonly SettingKey<DisplayLanguage> UiLanguage = new SettingKey<DisplayLanguage>("ui.language", DisplayLanguage.Auto);

        // Rich Presence
        public static readonly SettingKey<bool> PresenceEnabled = new SettingKey<bool>("presence.enabled", true);
        public static readonly SettingKey<bool> PresencePaused = new SettingKey<bool>("presence.paused", false);
        public static readonly SettingKey<bool> AutoConnect = new SettingKey<bool>("presence.autoConnect", true);
        public static readonly SettingKey<string> ApplicationId = new SettingKey<string>("presence.applicationId", "", false, v => v.Trim());
        public static readonly SettingKey<DisplayLanguage> PresenceLanguage = new SettingKey<DisplayLanguage>("presence.language", DisplayLanguage.Auto);
        public static readonly SettingKey<bool> AutoDetect = new SettingKey<bool>("presence.autoDetect", true, true);
        public static readonly SettingKey<PresenceMode> Mode = new SettingKey<PresenceMode>("presence.mode", PresenceMode.Detailed, true);
        public static readonly SettingKey<IconStyle> Icons = new SettingKey<IconStyle>("presence.iconStyle", IconStyle.Simple, true);
        public static readonly SettingKey<PrivacyMode> Privacy = new SettingKey<PrivacyMode>("presence.privacy", PrivacyMode.Normal, true);
        public static readonly SettingKey<WorkMode> Work = new SettingKey<WorkMode>("presence.workMode", WorkMode.Auto, true);

        // Discord への共有に同意したときの公開項目。シーンや作品の名前は既定で非公開。
        public static readonly SettingKey<bool> ShowProjectName = Show("projectName", true);
        public static readonly SettingKey<bool> ShowAvatarName = Show("avatarName", false);
        public static readonly SettingKey<bool> ShowWorldName = Show("worldName", false);
        public static readonly SettingKey<bool> ShowSceneName = Show("sceneName", false);
        public static readonly SettingKey<bool> ShowObjectName = Show("objectName", false);
        public static readonly SettingKey<bool> ShowUnityVersion = Show("unityVersion", false);
        public static readonly SettingKey<bool> ShowSdkVersion = Show("sdkVersion", false);
        public static readonly SettingKey<bool> ShowPlatform = Show("platform", true);
        public static readonly SettingKey<bool> ShowActivity = Show("activity", true);
        public static readonly SettingKey<bool> ShowElapsed = Show("elapsed", true);
        public static readonly SettingKey<bool> ShowCustomText = Show("customText", false);
        public static readonly SettingKey<bool> ShowLinks = Show("links", false);

        public static readonly SettingKey<string> CustomDetails = Text("custom.details", 200);
        public static readonly SettingKey<string> CustomState = Text("custom.state", 200);
        public static readonly SettingKey<string> AvatarName = Text("custom.avatarName", 100);
        public static readonly SettingKey<string> WorldName = Text("custom.worldName", 100);
        public static readonly SettingKey<string> LinkLabel1 = Text("link.1.label", 32);
        public static readonly SettingKey<string> LinkUrl1 = Text("link.1.url", 512);
        public static readonly SettingKey<string> LinkLabel2 = Text("link.2.label", 32);
        public static readonly SettingKey<string> LinkUrl2 = Text("link.2.url", 512);

        // 作業時間の記録
        public static readonly SettingKey<bool> TrackingEnabled = new SettingKey<bool>("tracking.enabled", true, true);
        /// <summary>離席とみなすまでの分数。0 は無効。</summary>
        public static readonly SettingKey<int> IdleMinutes =
            new SettingKey<int>("tracking.idleMinutes", 5, true, v => Array.IndexOf(IdleMinuteChoices, v) >= 0 ? v : 5);

        public static readonly int[] IdleMinuteChoices = { 5, 15, 30, 0 };

        private static SettingKey<bool> Show(string name, bool defaultValue) => new SettingKey<bool>("show." + name, defaultValue, true);

        private static SettingKey<string> Text(string name, int maxLength) =>
            new SettingKey<string>(name, "", true, v => v.Length <= maxLength ? v : v.Substring(0, maxLength));
    }
}
