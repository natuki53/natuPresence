using System;
using System.Collections.Generic;
using Natu.Presence.Chatbox;
using Natu.Presence.Discord;
using Natu.Presence.Localization;
using Natu.Presence.Projects;
using Natu.Presence.Settings;
using Natu.Presence.Storage;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Natu.Presence.UI
{
    internal sealed class PresenceWindow : EditorWindow
    {
        private const string MenuRoot = "Tools/" + Product.Name + "/";
        private const string PauseMenu = MenuRoot + "Discord への共有を一時停止";
        private const float NarrowWidth = 560;
        // サイドバーと余白を除いて、集計欄の各列に約 150px を確保する。
        private const float FourColumnWidth = 760;

        [SerializeField] private int _page;

        private readonly List<Func<PresencePage>> _factories = new List<Func<PresencePage>>();
        private readonly Dictionary<int, PresencePage> _pages = new Dictionary<int, PresencePage>();
        private readonly List<Button> _tabs = new List<Button>();
        private PresenceRuntime _runtime;
        private Localizer _text;
        private VisualElement _content;
        private VisualElement _notices;
        private VisualElement _consent;
        private VisualElement _body;
        private Label _discordStatus;
        private Label _chatboxStatus;
        private Label _trackingStatus;
        private DisplayLanguage _language;
        private WindowFont _font;

        [MenuItem(MenuRoot + "ウィンドウを開く", false, 10)]
        public static void Open() => GetWindow<PresenceWindow>().Show();

        [MenuItem(PauseMenu, false, 30)]
        private static void TogglePause()
        {
            var settings = PresenceRuntime.Current.Settings;
            settings.SetGlobal(SettingKeys.PresencePaused, !settings.GetGlobal(SettingKeys.PresencePaused));
        }

        [MenuItem(PauseMenu, true)]
        private static bool ValidateTogglePause()
        {
            var settings = PresenceRuntime.Current?.Settings;
            Menu.SetChecked(PauseMenu, settings != null && settings.GetGlobal(SettingKeys.PresencePaused));
            return settings != null && settings.MayShare;
        }

        private void OnEnable()
        {
            titleContent = new GUIContent(Product.Name, AssetDatabase.LoadAssetAtPath<Texture2D>(Product.PackageRoot + "/Editor/UI/Icons/natuPresence.png"));
            minSize = new Vector2(360, 320);
        }

        private void CreateGUI() => rootVisualElement.schedule.Execute(Tick).Every(1000).StartingIn(0);

        private void OnDisable()
        {
            Detach();
            _font?.Dispose();
            _font = null;
        }

        private void Detach()
        {
            if (_runtime == null) return;
            _runtime.Settings.Changed -= OnSettingsChanged;
            _runtime.History.Changed -= RefreshPage;
            _runtime.ProjectChanged -= OnProjectChanged;
            _runtime = null;
        }

        /// <summary>Domain Reload の直後は本体の準備が終わっていないため、使えるようになってから組み立てる。</summary>
        private void Tick()
        {
            var current = PresenceRuntime.Current;
            if (current == null) return;
            if (_runtime != current)
            {
                Detach();
                _runtime = current;
                _runtime.Settings.Changed += OnSettingsChanged;
                _runtime.History.Changed += RefreshPage;
                _runtime.ProjectChanged += OnProjectChanged;
                Build();
            }
            UpdateStatus();
            UpdateNotices();
            if (_runtime.Settings.HasDecidedConsent) _pages[_page].Tick();
        }

        private void OnSettingsChanged()
        {
            if (_language != _runtime.Settings.GetGlobal(SettingKeys.UiLanguage)) Build();
            else if (_consent != null && _consent.style.display != DisplayStyle.None && _runtime.Settings.HasDecidedConsent) ShowBody();
            else RefreshPage();
            UpdateStatus();
        }

        private void OnProjectChanged()
        {
            UpdateNotices();
            RefreshPage();
        }

        private void Build()
        {
            _language = _runtime.Settings.GetGlobal(SettingKeys.UiLanguage);
            _text = Localizer.For(_language);
            var root = rootVisualElement;
            root.Clear();
            Ui.ApplyStyle(root);
            (_font = _font ?? new WindowFont()).Apply(root);
            root.UnregisterCallback<GeometryChangedEvent>(OnResize);
            root.RegisterCallback<GeometryChangedEvent>(OnResize);
            // 初回の Tick より前にウィンドウの幅が確定していることがある。
            ApplyLayout(root, root.layout.width);

            _notices = new VisualElement().Class("np-notices").AddTo(root);
            _consent = new ConsentView(_runtime, _text, message => ShowNotification(new GUIContent(message))).AddTo(root);
            _body = new VisualElement().Class("np-body").AddTo(root);
            var nav = new VisualElement().Class("np-nav").AddTo(_body);
            _content = new VisualElement().Class("np-content").AddTo(_body);

            Action<string> notify = message => ShowNotification(new GUIContent(message));
            _factories.Clear();
            _pages.Clear();
            _tabs.Clear();
            AddPage(nav, "page.dashboard", () => new DashboardPage(_runtime, _text));
            AddPage(nav, "page.presence", () => new PresenceSettingsPage(_runtime, _text, notify));
            AddPage(nav, "page.chatbox", () => new ChatboxPage(_runtime, _text, notify, _font));
            AddPage(nav, "page.projects", () => new ProjectsPage(_runtime, _text, notify));
            AddPage(nav, "page.history", () => new HistoryPage(_runtime, _text));
            AddPage(nav, "page.settings", () => new SettingsPage(_runtime, _text, notify));
            AddPage(nav, "page.about", () => new AboutPage(_runtime, _text));

            var status = new VisualElement().Class("np-status").AddTo(root);
            _discordStatus = Ui.Text("", "np-status-item").AddTo(status);
            _chatboxStatus = Ui.Text("", "np-status-item").AddTo(status);
            _trackingStatus = Ui.Text("", "np-status-item").AddTo(status);
            ShowBody();
        }

        private void AddPage(VisualElement nav, string titleKey, Func<PresencePage> create)
        {
            var index = _factories.Count;
            _factories.Add(create);
            _tabs.Add(Ui.Button(_text.Get(titleKey), () => ShowPage(index)).Class("np-tab").AddTo(nav));
        }

        private void ShowBody()
        {
            var decided = _runtime.Settings.HasDecidedConsent;
            _consent.Show(!decided);
            _body.Show(decided);
            if (decided) ShowPage(Mathf.Clamp(_page, 0, _factories.Count - 1));
        }

        private void ShowPage(int index)
        {
            _page = index;
            // ページは最初に開いたときに作る。
            if (!_pages.ContainsKey(index)) _pages[index] = _factories[index]().AddTo(_content);
            foreach (var pair in _pages) pair.Value.Show(pair.Key == index);
            for (var i = 0; i < _tabs.Count; i++) _tabs[i].EnableInClassList("np-tab-selected", i == index);
            RefreshPage();
        }

        private void RefreshPage()
        {
            if (_runtime.Settings.HasDecidedConsent) _pages[_page].Refresh();
        }

        private void OnResize(GeometryChangedEvent change) =>
            ApplyLayout(rootVisualElement, change.newRect.width);

        internal static void ApplyLayout(VisualElement root, float width)
        {
            root.EnableInClassList("np-narrow", width < NarrowWidth);
            root.EnableInClassList("np-two-columns", width < FourColumnWidth);
        }

        private void UpdateStatus()
        {
            _discordStatus.text = "Discord: " + StatusText(_runtime, _text);
            var chatbox = _runtime.ChatboxState;
            _chatboxStatus.Show(chatbox != ChatboxStatus.Off);
            if (chatbox != ChatboxStatus.Off) _chatboxStatus.text = "VRChat: " + _text.Get("chatbox.status." + chatbox);
            string tracking;
            if (!_runtime.Settings.HasDecidedConsent) tracking = _text.Get("tracking.notStarted");
            else if (_runtime.History.Status == HistoryStatus.Failed) tracking = _text.Get("tracking.failed");
            else if (!_runtime.IsTracking) tracking = _text.Get("tracking.off");
            else if (!_runtime.IsActiveProject) tracking = _text.Get("tracking.otherProject");
            else if (_runtime.Snapshot.Activity.Kind == ActivityKind.Away) tracking = _text.Get("tracking.away");
            else tracking = _text.Get("tracking.on");
            _trackingStatus.text = _text.Get("tracking.label") + ": " + tracking;
        }

        internal static string StatusText(PresenceRuntime runtime, Localizer text)
        {
            var settings = runtime.Settings;
            if (!settings.MayShare) return text.Get("discord.off");
            if (settings.Get(SettingKeys.Privacy) == PrivacyMode.Stopped) return text.Get("discord.private");
            if (!DiscordRpcClient.IsValidApplicationId(settings.DiscordApplicationId)) return text.Get("discord.NotConfigured");
            if (settings.GetGlobal(SettingKeys.PresencePaused)) return text.Get("discord.paused");
            if (!runtime.IsActiveProject) return text.Get("discord.otherProject");
            var status = text.Get("discord." + runtime.DiscordStatus);
            return runtime.DiscordError == null ? status : $"{status} ({runtime.DiscordError})";
        }

        // ---- 利用者の判断が必要なお知らせ

        private string _noticeKey;

        private void UpdateNotices()
        {
            var key = NoticeKey();
            if (key == _noticeKey && _notices.childCount > 0 == (key != "")) return;
            _noticeKey = key;
            _notices.Clear();
            if (key == "") return;

            if (_runtime.History.Status == HistoryStatus.Failed)
            {
                AddNotice(_text.Get(_runtime.History.ErrorKey), HelpBoxMessageType.Error);
                return;
            }
            if (_runtime.History.Recovered) AddNotice(_text.Get("storage.recovered"), HelpBoxMessageType.Warning);
            if (_runtime.Identity?.CopiedFrom != null)
            {
                var source = _runtime.Identity.CopiedFrom;
                AddNotice(_text.Get("identity.copied"), HelpBoxMessageType.Info,
                    Ui.Button(_text.Get("identity.separate"), _runtime.KeepSeparate),
                    Ui.Button(_text.Get("identity.same"), () => _runtime.LinkProject(source, ShowLinkError)));
            }
            else if (_runtime.LinkCandidate != null)
            {
                var candidate = _runtime.LinkCandidate;
                AddNotice(_text.Format("identity.candidate", candidate.Project.DisplayName, _text.Duration(candidate.WorkMs)), HelpBoxMessageType.Info,
                    Ui.Button(_text.Get("identity.continue"), () => _runtime.LinkProject(candidate.Project.Id, ShowLinkError)),
                    Ui.Button(_text.Get("identity.new"), _runtime.KeepSeparate));
            }
        }

        private string NoticeKey()
        {
            if (!_runtime.Settings.HasDecidedConsent) return "";
            if (_runtime.History.Status == HistoryStatus.Failed) return "failed";
            var key = _runtime.History.Recovered ? "recovered" : "";
            if (_runtime.Identity?.CopiedFrom != null) return key + "copied";
            return _runtime.LinkCandidate != null ? key + "candidate" : key;
        }

        private void AddNotice(string message, HelpBoxMessageType type, params VisualElement[] actions)
        {
            var box = new HelpBox(message, type).Class("np-notice").AddTo(_notices);
            if (actions.Length > 0) Ui.Row(actions).Class("np-notice-actions").AddTo(box);
        }

        private void ShowLinkError(Exception error) => ShowNotification(new GUIContent(_text.Get("error.operation")));
    }
}
