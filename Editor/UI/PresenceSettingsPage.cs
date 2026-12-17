using System;
using System.IO;
using Natu.Presence.Discord;
using Natu.Presence.Localization;
using Natu.Presence.Privacy;
using Natu.Presence.Settings;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;

namespace Natu.Presence.UI
{
    /// <summary>Discord に表示する内容の設定と、送信する内容のプレビュー。</summary>
    internal sealed class PresenceSettingsPage : PresencePage
    {
        private readonly SettingsForm _form;
        private readonly PresencePreview _preview;
        private readonly Label _status;
        private readonly Label _lastSent;
        private readonly Button _pause;
        private readonly Button _reconnect;
        private readonly HelpBox _linkError;
        private readonly HelpBox _needsId;

        public PresenceSettingsPage(PresenceRuntime runtime, Localizer text, Action<string> notify) : base(runtime, text)
        {
            _form = new SettingsForm(runtime.Settings, text, notify);

            var state = Ui.Section(contentContainer, L.Get("presence.status"));
            _needsId = new HelpBox(L.Get("presence.needsId"), HelpBoxMessageType.Info).AddTo(state);
            Ui.Field(L.Get("presence.connection"), _status = Ui.Text("")).AddTo(state);
            Ui.Field(L.Get("presence.lastSent"), _lastSent = Ui.Text("")).AddTo(state);
            _pause = Ui.Button("", TogglePause);
            _reconnect = Ui.Button(L.Get("presence.reconnect"), Runtime.Reconnect);
            Ui.Field(L.Get("presence.controls"), _pause, _reconnect).AddTo(state);

            var preview = Ui.Section(contentContainer, L.Get("presence.preview"));
            _preview = new PresencePreview(L).AddTo(preview);

            _form.ScopeSelector(contentContainer);

            var mode = Ui.Section(contentContainer, L.Get("presence.mode.section"));
            _form.Choice(mode, SettingKeys.Privacy, "setting.privacy", PrivacyMode.Normal, PrivacyMode.GenericOnly, PrivacyMode.Stopped);
            _form.Choice(mode, SettingKeys.Mode, "setting.mode", PresenceMode.Detailed, PresenceMode.Simple, PresenceMode.Custom);
            _form.Choice(mode, SettingKeys.Icons, "setting.iconStyle", IconStyle.Simple, IconStyle.Cute, IconStyle.Cool);
            _form.Choice(mode, SettingKeys.PresenceLanguage, "setting.language", DisplayLanguage.Auto, DisplayLanguage.Japanese, DisplayLanguage.English);

            var show = Ui.Section(contentContainer, L.Get("presence.show"));
            _form.Toggle(show, SettingKeys.ShowActivity, "show.activity");
            _form.Toggle(show, SettingKeys.ShowProjectName, "show.projectName");
            _form.Toggle(show, SettingKeys.ShowPlatform, "show.platform");
            _form.Toggle(show, SettingKeys.ShowElapsed, "show.elapsed");
            _form.Toggle(show, SettingKeys.ShowAvatarName, "show.avatarName");
            _form.Toggle(show, SettingKeys.ShowWorldName, "show.worldName");
            _form.Toggle(show, SettingKeys.ShowSceneName, "show.sceneName");
            _form.Toggle(show, SettingKeys.ShowObjectName, "show.objectName");
            _form.Toggle(show, SettingKeys.ShowUnityVersion, "show.unityVersion");
            _form.Toggle(show, SettingKeys.ShowSdkVersion, "show.sdkVersion");
            _form.Toggle(show, SettingKeys.ShowCustomText, "show.customText");
            _form.Toggle(show, SettingKeys.ShowLinks, "show.links");

            var names = Ui.Section(contentContainer, L.Get("presence.names"));
            _form.TextField(names, SettingKeys.AvatarName, "setting.avatarName");
            _form.TextField(names, SettingKeys.WorldName, "setting.worldName");

            var custom = Ui.Section(contentContainer, L.Get("presence.custom"));
            _form.TextField(custom, SettingKeys.CustomDetails, "setting.customDetails");
            _form.TextField(custom, SettingKeys.CustomState, "setting.customState");
            Ui.Text(L.Get("presence.custom.help"), "np-paragraph", "np-dim").AddTo(custom);

            var links = Ui.Section(contentContainer, L.Get("presence.links"));
            _form.TextField(links, SettingKeys.LinkLabel1, "setting.linkLabel1");
            _form.TextField(links, SettingKeys.LinkUrl1, "setting.linkUrl1");
            _form.TextField(links, SettingKeys.LinkLabel2, "setting.linkLabel2");
            _form.TextField(links, SettingKeys.LinkUrl2, "setting.linkUrl2");
            _linkError = new HelpBox(L.Get("presence.links.invalid"), HelpBoxMessageType.Warning).AddTo(links);
            Ui.Text(L.Get("presence.links.help"), "np-paragraph", "np-dim").AddTo(links);
        }

        public override void Refresh()
        {
            _form.Refresh();
            _linkError.Show(IsInvalid(SettingKeys.LinkUrl1) || IsInvalid(SettingKeys.LinkUrl2));
            Tick();
        }

        public override void Tick()
        {
            var settings = Runtime.Settings;
            _status.text = PresenceWindow.StatusText(Runtime, L);
            var sent = Runtime.LastSentUtc;
            _lastSent.text = sent == null ? L.Get("presence.neverSent") : sent.Value.ToLocalTime().ToString("T", L.Culture);
            _needsId.Show(settings.MayShare && !DiscordRpcClient.IsValidApplicationId(settings.DiscordApplicationId));
            _pause.text = L.Get(settings.GetGlobal(SettingKeys.PresencePaused) ? "presence.resume" : "presence.pause");
            _pause.SetEnabled(settings.MayShare);
            _reconnect.SetEnabled(settings.MayShare);
            _preview.Set(Runtime.ComposePreview(), Runtime.Clock.UtcNow);
        }

        private void TogglePause() =>
            Runtime.Settings.SetGlobal(SettingKeys.PresencePaused, !Runtime.Settings.GetGlobal(SettingKeys.PresencePaused));

        private bool IsInvalid(SettingKey<string> key)
        {
            var url = Runtime.Settings.Get(key);
            return url != "" && !TextGuard.TryGetLink(url, out _);
        }
    }

    /// <summary>送信する内容を、Discord の画面を模倣せずに項目ごとに示す。</summary>
    internal sealed class AssetImage : VisualElement
    {
        private string _name;
        private Texture2D _texture;

        public AssetImage() => this.Show(false);

        /// <summary>登録用に同梱している画像を表示する。アセットとしては取り込まれないため、使うときだけ読み込む。</summary>
        public void Set(string name)
        {
            if (_name == name) return;
            Clear();
            _name = name;
            var folder = PackageInfo.FindForAssembly(typeof(AssetImage).Assembly)?.resolvedPath;
            var path = name == null || folder == null ? null : Path.Combine(folder, "docs", "discord-assets~", name + ".png");
            if (path == null || !File.Exists(path)) return;
            // 小さく表示しても粗くならないように、縮小版も作る。
            _texture = new Texture2D(2, 2, TextureFormat.RGBA32, true) { hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Trilinear };
            _texture.LoadImage(File.ReadAllBytes(path), true);
            style.backgroundImage = _texture;
            this.Show(true);
        }

        public new void Clear()
        {
            _name = null;
            style.backgroundImage = StyleKeyword.None;
            this.Show(false);
            if (_texture != null) Object.DestroyImmediate(_texture);
            _texture = null;
        }
    }

    internal sealed class PresencePreview : VisualElement
    {
        private readonly Localizer _text;
        private readonly VisualElement _card = new VisualElement().Class("np-box", "np-preview-card");
        private readonly AssetImage _large = new AssetImage();
        private readonly AssetImage _small = new AssetImage();
        private readonly Label _stopped;
        private PresenceActivity _shown;
        private bool _isSet;
        private readonly Label _applicationName = Ui.Text("", "np-preview-line", "np-preview-details");
        private readonly Label _details = Ui.Text("", "np-preview-line");
        private readonly Label _state = Ui.Text("", "np-preview-line");
        private readonly Label _elapsed = Ui.Text("", "np-preview-line", "np-dim");
        private readonly Label _image = Ui.Text("", "np-preview-line", "np-dim");
        private readonly VisualElement _buttons = new VisualElement().Class("np-row", "np-preview-buttons");

        public PresencePreview(Localizer text)
        {
            _text = text;
            this.Class("np-preview");
            var icon = new VisualElement().Class("np-preview-icon").AddTo(_card);
            icon.Add(_large.Class("np-preview-large"));
            icon.Add(_small.Class("np-preview-small"));
            RegisterCallback<DetachFromPanelEvent>(_ =>
            {
                _large.Clear();
                _small.Clear();
                _isSet = false;
            });
            var lines = new VisualElement().Class("np-preview-lines").AddTo(_card);
            lines.Add(_applicationName);
            lines.Add(_details);
            lines.Add(_state);
            lines.Add(_elapsed);
            lines.Add(_image);
            lines.Add(_buttons);
            Add(_card);
            _stopped = Ui.Text(text.Get("presence.preview.stopped"), "np-paragraph", "np-dim").AddTo(this);
        }

        public void Set(PresenceActivity activity, DateTime utcNow)
        {
            if (activity != null)
            {
                var elapsed = activity.StartedUtcMs is long started ? utcNow - UnixTime.FromMs(started) : (TimeSpan?)null;
                Line(_elapsed, elapsed == null ? null : _text.Format("presence.preview.elapsed", $"{(int)elapsed.Value.TotalHours}:{elapsed.Value:mm\\:ss}"));
            }
            if (_isSet && ReferenceEquals(activity, _shown)) return;
            _isSet = true;
            _shown = activity;
            _card.Show(activity != null);
            _stopped.Show(activity == null);
            if (activity == null) return;
            _large.Set(activity.LargeImage);
            _small.Set(activity.SmallImage);
            Line(_applicationName, activity.ApplicationName);
            _details.EnableInClassList("np-preview-details", activity.ApplicationName == null);
            Line(_details, activity.Details);
            Line(_state, activity.State);
            Line(_image, _text.Format("presence.preview.image",
                activity.SmallText == null ? activity.LargeText : activity.LargeText + " / " + activity.SmallText));
            _buttons.Clear();
            foreach (var pair in activity.Buttons) new Label(pair.Key) { tooltip = pair.Value }.Literal().Class("np-preview-button").AddTo(_buttons);
        }

        private static void Line(Label label, string value)
        {
            label.Show(!string.IsNullOrEmpty(value));
            if (label.text != value) label.text = value ?? "";
        }
    }
}
