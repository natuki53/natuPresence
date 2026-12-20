using System;
using System.IO;
using Natu.Presence.Localization;
using Natu.Presence.Settings;
using UnityEngine.UIElements;

namespace Natu.Presence.UI
{
    /// <summary>初回の説明と同意。共有先と記録を別々に選べ、すべて初期状態はオフ。</summary>
    internal sealed class ConsentView : ScrollView
    {
        public ConsentView(PresenceRuntime runtime, Localizer text, Action<string> notify) : base(ScrollViewMode.Vertical)
        {
            this.Class("np-page");
            Ui.Text(text.Get("consent.title"), "np-title").AddTo(this);
            Ui.Text(text.Get("consent.intro"), "np-paragraph").AddTo(this);

            var tracking = Option(text, "consent.tracking");
            var presence = Option(text, "consent.presence");
            var project = new Toggle
            {
                text = text.Get("consent.project"),
                value = runtime.Settings.GetGlobal(SettingKeys.ShowProjectName),
            }.Class("np-option-toggle", "np-option-detail").AddTo(presence.parent);
            project.Show(false);
            presence.RegisterValueChangedCallback(change => project.Show(change.newValue));
            var chatbox = Option(text, "consent.chatbox");

            Ui.Text(text.Get("consent.note"), "np-paragraph", "np-dim", "np-consent-note").AddTo(this);
            Ui.Row(
                Ui.Button(text.Get("consent.start"), () =>
                    Save(runtime, presence.value, tracking.value, () => notify(text.Get("settings.saveFailed")), project.value, chatbox.value)),
                Ui.Button(text.Get("about.privacy"), OpenPrivacyPolicy)).Class("np-consent-actions").AddTo(this);
        }

        internal static void Save(PresenceRuntime runtime, bool share, bool track, Action failed, bool? showProjectName = null,
            bool chatbox = false)
        {
            try
            {
                runtime.Settings.SaveConsent(share, track, showProjectName, chatbox);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                failed();
            }
        }

        private Toggle Option(Localizer text, string key)
        {
            var box = new VisualElement().Class("np-box", "np-option").AddTo(this);
            var toggle = new Toggle { text = text.Get(key) }.Class("np-option-toggle").AddTo(box);
            Ui.Text(text.Get(key + ".detail"), "np-paragraph", "np-option-detail").AddTo(box);
            return toggle;
        }

        private static void OpenPrivacyPolicy() => DocumentWindow.Open("PRIVACY.md");
    }
}
