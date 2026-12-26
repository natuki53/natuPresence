using System;
using System.IO;
using System.Text;
using Natu.Presence.Discord;
using Natu.Presence.Localization;
using Natu.Presence.Settings;
using Natu.Presence.Storage;
using UnityEditor;
using UnityEngine.UIElements;

namespace Natu.Presence.UI
{
    internal sealed class SettingsPage : PresencePage
    {
        private readonly SettingsForm _form;
        private readonly Action<string> _notify;
        private readonly HelpBox _invalidId;
        private readonly Toggle _share;
        private readonly Toggle _chatbox;
        private readonly Toggle _track;

        public SettingsPage(PresenceRuntime runtime, Localizer text, Action<string> notify) : base(runtime, text)
        {
            _notify = notify;
            _form = new SettingsForm(runtime.Settings, text, notify);

            var features = Ui.Section(contentContainer, L.Get("settings.features"));
            _share = FeatureToggle(features, "setting.share", value => SaveFeature(share: value));
            _chatbox = FeatureToggle(features, "setting.chatbox", value => SaveFeature(chatbox: value));
            _track = FeatureToggle(features, "setting.track", value => SaveFeature(track: value));

            _form.ScopeSelector(contentContainer);
            var general = Ui.Section(contentContainer, L.Get("settings.general"));
            _form.Choice(general, SettingKeys.UiLanguage, "setting.uiLanguage", DisplayLanguage.Auto, DisplayLanguage.Japanese, DisplayLanguage.English);
            _form.Choice(general, SettingKeys.Work, "setting.workMode", WorkMode.Auto, WorkMode.Avatar, WorkMode.World);
            _form.Toggle(general, SettingKeys.AutoDetect, "setting.autoDetect");

            var tracking = Ui.Section(contentContainer, L.Get("settings.tracking"));
            _form.ProjectToggle(tracking, SettingKeys.TrackingEnabled, "setting.trackingEnabled");
            _form.Choice(tracking, SettingKeys.IdleMinutes, "setting.idle", SettingKeys.IdleMinuteChoices);

            var discord = Ui.Section(contentContainer, "Discord");
            _form.Toggle(discord, SettingKeys.AutoConnect, "setting.autoConnect");
            var customApp = new Foldout
            {
                text = L.Get("setting.applicationId.custom"),
                value = runtime.Settings.GetGlobal(SettingKeys.ApplicationId) != "",
            }.AddTo(discord);
            _form.TextField(customApp, SettingKeys.ApplicationId, "setting.applicationId");
            _invalidId = new HelpBox(L.Get("setting.applicationId.invalid"), HelpBoxMessageType.Warning).AddTo(customApp);
            Ui.Text(L.Get("setting.applicationId.help"), "np-paragraph", "np-dim").AddTo(customApp);
            Ui.Field(L.Get("setting.applicationId.howTo"), Ui.Button(L.Get("setting.applicationId.guide"), () => DocumentWindow.Open(Product.GuidePath))).AddTo(customApp);

            var data = Ui.Section(contentContainer, L.Get("settings.data"));
            Ui.Field(L.Get("data.export"), Ui.Button("JSON", () => Export("json")), Ui.Button("CSV", () => Export("csv"))).AddTo(data);
            Ui.Field(L.Get("data.importFrom"), Ui.Button("JSON", Import)).AddTo(data);
            Ui.Field(L.Get("data.folder"), Ui.Button(L.Get("data.openFolder"),
                () => EditorUtility.RevealInFinder(DataDirectory.Resolve().SettingsFile))).AddTo(data);
            Ui.Field(L.Get("data.history"), Ui.Button(L.Get("data.deleteAll"), DeleteAll)).AddTo(data);
            Ui.Text(L.Get("data.export.help"), "np-paragraph", "np-dim").AddTo(data);
        }

        private Toggle FeatureToggle(VisualElement parent, string labelKey, Action<bool> changed)
        {
            var toggle = new Toggle(L.Get(labelKey)) { tooltip = L.Get(labelKey + ".tip") }.Class("np-field").AddTo(parent);
            toggle.RegisterValueChangedCallback(change => changed(change.newValue));
            return toggle;
        }

        /// <summary>オンにする操作を、その機能への同意として扱う。オフにすると、その場で送信や記録を止める。</summary>
        private void SaveFeature(bool? share = null, bool? track = null, bool? chatbox = null)
        {
            try
            {
                var settings = Runtime.Settings;
                if (chatbox.HasValue) settings.SetGlobal(SettingKeys.ConsentChatbox, chatbox.Value);
                else settings.SaveConsent(share ?? settings.MayShare, track ??
                    (settings.GetGlobal(SettingKeys.ConsentTracking) && settings.GetGlobal(SettingKeys.TrackingEnabled)));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                _notify(L.Get("settings.saveFailed"));
            }
            Refresh();
        }

        public override void Refresh()
        {
            _form.Refresh();
            var settings = Runtime.Settings;
            _share.SetValueWithoutNotify(settings.MayShare);
            _chatbox.SetValueWithoutNotify(settings.MayUseChatbox);
            _track.SetValueWithoutNotify(settings.GetGlobal(SettingKeys.ConsentTracking) && settings.GetGlobal(SettingKeys.TrackingEnabled));
            var id = settings.GetGlobal(SettingKeys.ApplicationId);
            _invalidId.Show(id != "" && !DiscordRpcClient.IsValidApplicationId(id));
        }

        private void Export(string extension)
        {
            var path = EditorUtility.SaveFilePanel(L.Get("data.export.title"), "", $"natuPresence-{DateTime.Now:yyyyMMdd}", extension);
            if (string.IsNullOrEmpty(path)) return;
            Runtime.SaveUnsavedTime();
            Runtime.History.Run(store =>
            {
                if (store == null) throw new InvalidOperationException("history is unavailable");
                var archive = store.ReadArchive();
                if (extension == "json") AtomicFile.WriteAllText(path, HistoryTransfer.ToJson(archive, DateTime.UtcNow));
                // 表計算ソフトが文字コードを判別できるように BOM を付ける。
                else File.WriteAllText(path, HistoryTransfer.ToCsv(archive, TimeZoneInfo.Local), new UTF8Encoding(true));
                return archive.Sessions.Count;
            }, count => _notify(L.Format("data.exported", count)), _ => _notify(L.Get("error.export")));
        }

        private void Import()
        {
            var path = EditorUtility.OpenFilePanel(L.Get("data.import"), "", "json");
            if (string.IsNullOrEmpty(path)) return;
            Runtime.History.Run(store =>
            {
                if (store == null) throw new InvalidOperationException("history is unavailable");
                return store.Import(HistoryTransfer.FromJson(HistoryTransfer.ReadImportFile(path)));
            }, result =>
            {
                Runtime.History.NotifyChanged();
                EditorUtility.DisplayDialog(Product.Name,
                    L.Format("data.imported", result.AddedSessions, result.AddedProjects, result.SkippedSessions), "OK");
            }, error => EditorUtility.DisplayDialog(Product.Name,
                error is ImportRejectedException ? L.Format("data.import.rejected", error.Message) : L.Get("error.import"), "OK"));
        }

        private void DeleteAll()
        {
            if (!EditorUtility.DisplayDialog(Product.Name, L.Get("data.deleteAll.confirm"), L.Get("data.deleteAll.ok"), L.Get("cancel"))) return;
            Runtime.DeleteHistory(null, _ => _notify(L.Get("error.operation")));
        }
    }
}
