using System;
using System.Collections.Generic;
using System.IO;
using Natu.Presence.Chatbox;
using Natu.Presence.Localization;
using Natu.Presence.Settings;
using UnityEngine.UIElements;

namespace Natu.Presence.UI
{
    internal sealed class ChatboxPage : PresencePage
    {
        private readonly SettingsForm _form;
        private readonly WindowFont _font;
        private readonly Label _preview;
        private readonly Label _heading;
        private readonly DropdownField _interval;
        private readonly Label _status;
        private readonly Label _lastSent;
        private readonly Button _send;

        public ChatboxPage(PresenceRuntime runtime, Localizer text, Action<string> notify, WindowFont font = null) : base(runtime, text)
        {
            _font = font;
            _form = new SettingsForm(runtime.Settings, text, notify);
            var columns = new VisualElement().Class("np-chatbox-columns").AddTo(contentContainer);
            var design = Ui.Section(columns, L.Get("chatbox.preview"));
            _heading = design.Q<Label>(className: "np-heading");
            _form.Choice(design, SettingKeys.ChatboxDesign, "chatbox.preset",
                ChatboxPreset.Modern, ChatboxPreset.Minimal, ChatboxPreset.Elegant,
                ChatboxPreset.Cute, ChatboxPreset.Compact, ChatboxPreset.Cyber);
            _preview = Ui.Text("", "np-box", "np-chatbox-preview").AddTo(design);

            var sending = Ui.Section(columns, L.Get("chatbox.sending"));
            _form.Toggle(sending, SettingKeys.ConsentChatbox, "setting.chatbox");
            _interval = CreateIntervalField(notify).AddTo(sending);
            Ui.Field(L.Get("chatbox.status"), _status = Ui.Text("")).AddTo(sending);
            Ui.Field(L.Get("presence.lastSent"), _lastSent = Ui.Text("")).AddTo(sending).tooltip = L.Get("chatbox.delivery");
            _send = Ui.Button(L.Get("chatbox.send"), () =>
            {
                if (Runtime.SendChatboxNow()) notify(L.Get("chatbox.sent"));
                Tick();
            });
            Ui.Field(L.Get("presence.controls"), _send).AddTo(sending);
        }

        private DropdownField CreateIntervalField(Action<string> notify)
        {
            var choices = new List<string>();
            for (var seconds = SettingKeys.MinChatboxSeconds; seconds <= SettingKeys.MaxChatboxSeconds; seconds++)
                choices.Add(L.Format("chatbox.interval.seconds", seconds));
            var onChange = L.Get("chatbox.mode.OnChange");
            var manual = L.Get("chatbox.mode.Manual");
            choices.Add(onChange);
            choices.Add(manual);
            var field = new DropdownField(L.Get("chatbox.interval"), choices, 0) { tooltip = L.Get("chatbox.interval.tip") };
            field.RegisterValueChangedCallback(change =>
            {
                try
                {
                    if (change.newValue == onChange) Runtime.Settings.SetGlobal(SettingKeys.ChatboxSending, ChatboxMode.OnChange);
                    else if (change.newValue == manual) Runtime.Settings.SetGlobal(SettingKeys.ChatboxSending, ChatboxMode.Manual);
                    else Runtime.Settings.SetChatboxInterval(choices.IndexOf(change.newValue) + SettingKeys.MinChatboxSeconds);
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    notify(L.Get("settings.saveFailed"));
                    Refresh();
                }
            });
            return field.Class("np-field");
        }

        public override void Refresh()
        {
            if (Runtime.Settings.Get(SettingKeys.ChatboxDesign) == ChatboxPreset.Cute) _font?.EnableCuteSymbols();
            _form.Refresh();
            var mode = Runtime.Settings.Get(SettingKeys.ChatboxSending);
            _interval.SetValueWithoutNotify(mode == ChatboxMode.Periodic
                ? L.Format("chatbox.interval.seconds", Runtime.Settings.Get(SettingKeys.ChatboxIntervalSeconds))
                : L.Get("chatbox.mode." + mode));
            var privacy = Runtime.Settings.Get(SettingKeys.Privacy);
            _heading.text = L.Get(Runtime.Project == null && privacy == PrivacyMode.Normal ? "chatbox.example" : "chatbox.preview");
            _preview.tooltip = privacy == PrivacyMode.Normal ? "" : L.Get("chatbox.privacy");
            Tick();
        }

        public override void Tick()
        {
            var state = Runtime.ChatboxState;
            _status.text = L.Get("chatbox.status." + state);
            _send.SetEnabled(ChatboxPublisher.CanSend(state));
            var sent = Runtime.LastChatboxSentUtc;
            _lastSent.text = sent == null ? L.Get("presence.neverSent") : sent.Value.ToLocalTime().ToString("T", L.Culture);
            _preview.text = Runtime.ComposeChatboxPreview() ?? L.Get("presence.preview.stopped");
        }
    }
}
