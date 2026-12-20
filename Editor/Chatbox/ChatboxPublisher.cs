using System;
using System.Collections.Generic;
using Natu.Presence.Localization;
using Natu.Presence.Privacy;
using Natu.Presence.Settings;

namespace Natu.Presence.Chatbox
{
    internal enum ChatboxStatus { Off, Starting, Private, OtherProject, Idle, Typing, Grace, Ready, Manual, Failed }

    /// <summary>選択された送信方法に合わせて、公開できる作業だけをチャットボックスに送る。</summary>
    internal sealed class ChatboxPublisher
    {
        private readonly SettingsStore _settings;
        private readonly IClock _clock;
        private readonly IChatboxSender _sender;
        private (ProjectKind Project, ActivityKind Activity)? _lastActivity;
        private long? _attemptedAt;
        private bool _failed;

        public ChatboxPublisher(SettingsStore settings, IClock clock, IChatboxSender sender)
        {
            _settings = settings;
            _clock = clock;
            _sender = sender;
            Pause = new ChatboxPause(clock);
        }

        public DateTime? LastSentUtc { get; private set; }
        public ChatboxPause Pause { get; }

        /// <summary>同じ Unity セッション内の再読み込みに限り、送信時刻と公開済みの分類を引き継ぐ。</summary>
        public string Save()
        {
            if (!_attemptedAt.HasValue) return "";
            return Json.Serialize(new Dictionary<string, object>
            {
                ["attemptedAt"] = _attemptedAt.Value,
                ["sentUtcTicks"] = LastSentUtc?.Ticks,
                ["failed"] = _failed,
                ["kind"] = (int?)_lastActivity?.Project,
                ["activity"] = (int?)_lastActivity?.Activity,
            });
        }

        public void Restore(string saved)
        {
            if (string.IsNullOrEmpty(saved)) return;
            Dictionary<string, object> state;
            try { state = Json.ParseObject(saved); }
            catch (JsonFormatException) { return; }

            // 失敗した試行にも間隔を適用する。時計が戻った場合は送信を止め続けない。
            if (!(state.GetLong("attemptedAt") is long attempt) || attempt < 0 || attempt > _clock.Stamp) return;
            _attemptedAt = attempt;
            _failed = state.TryGetValue("failed", out var failed) && failed is true;
            if (state.GetLong("sentUtcTicks") is long ticks && ticks >= 0 && ticks <= DateTime.MaxValue.Ticks)
                LastSentUtc = new DateTime(ticks, DateTimeKind.Utc);
            if (state.GetLong("kind") is long kind && state.GetLong("activity") is long activity &&
                kind >= 0 && kind <= int.MaxValue && Enum.IsDefined(typeof(ProjectKind), (int)kind) &&
                activity >= 0 && activity <= int.MaxValue && Enum.IsDefined(typeof(ActivityKind), (int)activity))
                _lastActivity = ((ProjectKind)kind, (ActivityKind)activity);
        }

        public ChatboxStatus Status(in EditorSnapshot snapshot, bool owned)
        {
            if (!_settings.MayUseChatbox) return ChatboxStatus.Off;
            if (!_settings.HasProject) return ChatboxStatus.Starting;
            if (_settings.Get(SettingKeys.Privacy) == PrivacyMode.Stopped) return ChatboxStatus.Private;
            if (!owned) return ChatboxStatus.OtherProject;
            switch (snapshot.Activity.Kind)
            {
                case ActivityKind.None:
                case ActivityKind.ProjectLoading:
                case ActivityKind.Waiting:
                case ActivityKind.Away:
                    return ChatboxStatus.Idle;
            }
            var manual = _settings.Get(SettingKeys.ChatboxSending) == ChatboxMode.Manual;
            var paused = Pause.Status;
            if (!manual && paused != ChatboxStatus.Ready) return paused;
            if (_failed) return ChatboxStatus.Failed;
            return manual ? ChatboxStatus.Manual : ChatboxStatus.Ready;
        }

        public static bool CanSend(ChatboxStatus status) =>
            status == ChatboxStatus.Ready || status == ChatboxStatus.Manual || status == ChatboxStatus.Failed ||
            status == ChatboxStatus.Typing || status == ChatboxStatus.Grace;

        public string Preview(in EditorSnapshot snapshot) => Compose(PublicContext.CreateForChatbox(snapshot, _settings));

        private string Compose(PublicContext context) =>
            ChatboxComposer.Compose(context, _settings.Get(SettingKeys.ChatboxDesign),
                Localizer.For(_settings.Get(SettingKeys.PresenceLanguage)), UnixTime.ToMs(_clock.UtcNow));

        public void Stop()
        {
            // 空文字を送ると、その後手動で入力されたチャットまで消してしまう。
            _lastActivity = null;
            _failed = false;
        }

        public bool Send(in EditorSnapshot snapshot, bool owned, bool manual, long? tickStarted = null)
        {
            var status = Status(snapshot, owned);
            if (!CanSend(status))
            {
                // 再読み込み直後の準備中は、直前の送信と同じ作業を再送しないようにする。
                var loading = status == ChatboxStatus.Starting || (status == ChatboxStatus.Idle &&
                    (snapshot.Activity.Kind == ActivityKind.None || snapshot.Activity.Kind == ActivityKind.ProjectLoading));
                if (!loading) Stop();
                return false;
            }

            var mode = _settings.Get(SettingKeys.ChatboxSending);
            // 更新処理の長さが毎回違っても、1 秒間隔の Tick を 999 ms と誤判定して間引かない。
            var now = tickStarted ?? _clock.Stamp;
            if (!manual)
            {
                if (mode == ChatboxMode.Manual || status == ChatboxStatus.Typing || status == ChatboxStatus.Grace) return false;
                // 短時間に複数の編集イベントが起きたら、次の更新で最新の状態だけを扱う。
                var interval = mode == ChatboxMode.Periodic ? _settings.Get(SettingKeys.ChatboxIntervalSeconds) * 1000L : 5_000;
                if (_attemptedAt.HasValue && now - _attemptedAt.Value < interval) return false;
            }

            var context = PublicContext.CreateForChatbox(snapshot, _settings);
            if (context == null) return false;
            var activity = (context.Kind, context.Activity);
            if (!manual && mode == ChatboxMode.OnChange && _lastActivity == activity && !_failed) return false;

            var message = Compose(context);
            if (!manual && Pause.Status != ChatboxStatus.Ready) return false;
            _attemptedAt = now;
            _failed = !_sender.TrySend(message);
            if (_failed) return false;
            _lastActivity = activity;
            LastSentUtc = _clock.UtcNow;
            return true;
        }
    }
}
