using System.Collections.Generic;
using Natu.Presence.Chatbox;
using Natu.Presence.Detection;
using Natu.Presence.Privacy;
using Natu.Presence.Settings;
using NUnit.Framework;

namespace Natu.Presence.Tests
{
    internal sealed class FakeChatbox : IChatboxSender
    {
        public readonly List<string> Messages = new List<string>();
        public bool Fail;

        public bool TrySend(string message)
        {
            Messages.Add(message);
            return !Fail;
        }
    }

    internal sealed class ChatboxPublisherTests : TemporaryDataTest
    {
        private ChatboxPublisher _publisher;
        private SettingsStore _settings;
        private FakeChatbox _sender;
        private EditorSnapshot _snapshot;

        [SetUp]
        public void SetUp()
        {
            _sender = new FakeChatbox();
            _settings = new SettingsStore(Data);
            _publisher = new ChatboxPublisher(_settings, Clock, _sender);
            _snapshot = new EditorSnapshot { Kind = ProjectKind.Avatar, SessionStartedUtc = Utc };
            Change(ActivityKind.Material);
        }

        private void Change(ActivityKind kind) => _snapshot.Activity = new ActivitySignal(kind, Confidence.Certain);

        private void Enable(ChatboxMode? mode = null)
        {
            _settings.SaveConsent(false, false, chatbox: true);
            if (mode.HasValue) _settings.SetGlobal(SettingKeys.ChatboxSending, mode.Value);
            _settings.SetGlobal(SettingKeys.PresenceLanguage, DisplayLanguage.Japanese);
            _settings.OpenProject(NewId());
        }

        [Test]
        public void FollowsPresenceSettingsAndProjectOverridesEvenWithLegacyChatboxOptions()
        {
            Enable();
            _settings.SetGlobal(new SettingKey<string>("chatbox.language", ""), "English");
            _settings.SetGlobal(new SettingKey<bool>("chatbox.elapsed", true), false);
            _settings.SetGlobal(new SettingKey<bool>("chatbox.details", true), false);
            Assert.That(_publisher.Preview(_snapshot), Does.Contain("アバター改変中").And.Contain("マテリアルを調整中").And.Contain("00:00:00"));
            _settings.SetGlobal(SettingKeys.PresenceLanguage, DisplayLanguage.English);
            _settings.SetProject(SettingKeys.ShowActivity, false);
            _settings.SetProject(SettingKeys.ShowElapsed, false);
            Assert.That(_publisher.Send(_snapshot, true, true), Is.True);
            Assert.That(_sender.Messages[0], Is.EqualTo("────  UNITY  ────\nAvatar Editing"));
            _settings.ClearProject(SettingKeys.ShowActivity);
            _settings.ClearProject(SettingKeys.ShowElapsed);
            Assert.That(_publisher.Preview(_snapshot), Does.Contain("Tweaking materials").And.Contain("00:00:00"));
        }

        [Test]
        public void PreviewDoesNotRequireOrGrantPermissionAndOldSettingsStayOff()
        {
            Assert.That(_settings.Get(SettingKeys.ChatboxDesign), Is.EqualTo(ChatboxPreset.Modern));
            Assert.That(_settings.Get(SettingKeys.ChatboxSending), Is.EqualTo(ChatboxMode.Periodic));
            Assert.That(_settings.Get(SettingKeys.ChatboxIntervalSeconds), Is.EqualTo(5));
            Assert.That(_publisher.Preview(_snapshot), Does.StartWith("────  UNITY"));
            Assert.That(_publisher.Send(_snapshot, true, true), Is.False);
            _settings.SaveConsent(true, true);
            _settings.OpenProject(NewId());
            Assert.That(_settings.MayUseChatbox, Is.False);
            Assert.That(_publisher.Send(_snapshot, true, false), Is.False);
            Assert.That(_publisher.Send(_snapshot, true, true), Is.False);
            Assert.That(_sender.Messages, Is.Empty);
        }

        [Test]
        public void BothPathsWaitForProjectPrivacyAndOwnership()
        {
            _settings.SaveConsent(false, false, chatbox: true);
            Assert.That(_publisher.Send(_snapshot, true, true), Is.False);
            _settings.OpenProject(NewId());
            Assert.That(_publisher.Send(_snapshot, false, false), Is.False);
            Assert.That(_publisher.Send(_snapshot, false, true), Is.False);
            _settings.SetProject(SettingKeys.Privacy, PrivacyMode.Stopped);
            Assert.That(_publisher.Send(_snapshot, true, false), Is.False);
            Assert.That(_publisher.Send(_snapshot, true, true), Is.False);
            Assert.That(_sender.Messages, Is.Empty);
        }

        [TestCase(ActivityKind.Waiting)]
        [TestCase(ActivityKind.Away)]
        [TestCase(ActivityKind.ProjectLoading)]
        public void PausesWithoutOverwritingChatAndResumesOnActivity(ActivityKind kind)
        {
            Enable();
            Assert.That(_publisher.Send(_snapshot, true, false), Is.True);
            Change(kind);
            Clock.Advance(90_000);
            Assert.That(_publisher.Send(_snapshot, true, false), Is.False);
            Assert.That(_publisher.Send(_snapshot, true, true), Is.False);
            Change(ActivityKind.Material);
            Assert.That(_publisher.Send(_snapshot, true, false), Is.True);
            Assert.That(_sender.Messages.Count, Is.EqualTo(2));
        }

        private void Press(ChatboxKeys keys)
        {
            _publisher.Pause.Update(ChatboxKeys.None);
            _publisher.Pause.Update(keys);
            _publisher.Pause.Update(ChatboxKeys.None);
        }

        [Test]
        public void SwitchingApplicationsAndUnrelatedKeysDoNotPausePeriodicUpdates()
        {
            Enable();
            _publisher.Pause.Update(ChatboxKeys.Outside);
            Assert.That(_publisher.Send(_snapshot, true, false), Is.True);
            _publisher.Pause.Update(ChatboxKeys.None);
            Assert.That(_publisher.Status(_snapshot, true), Is.EqualTo(ChatboxStatus.Ready));
            Press(ChatboxKeys.Outside | ChatboxKeys.Y);
            Assert.That(_publisher.Status(_snapshot, true), Is.EqualTo(ChatboxStatus.Ready));
            Press(ChatboxKeys.Enter);
            Assert.That(_publisher.Status(_snapshot, true), Is.EqualTo(ChatboxStatus.Ready));
            Press(ChatboxKeys.Escape);
            Clock.Advance(5_000);
            Assert.That(_publisher.Send(_snapshot, true, false), Is.True);
        }

        [Test]
        public void HeldKeysFromAnotherApplicationAndAutoRepeatDoNotStartNewChats()
        {
            Enable();
            _publisher.Pause.Update(ChatboxKeys.Outside);
            _publisher.Pause.Update(ChatboxKeys.Y);
            Assert.That(_publisher.Status(_snapshot, true), Is.EqualTo(ChatboxStatus.Ready));
            _publisher.Pause.Update(ChatboxKeys.None);
            _publisher.Pause.Update(ChatboxKeys.Y);
            _publisher.Pause.Update(ChatboxKeys.Y | ChatboxKeys.Escape);
            _publisher.Pause.Update(ChatboxKeys.Y);
            Assert.That(_publisher.Status(_snapshot, true), Is.EqualTo(ChatboxStatus.Ready));
        }

        [Test]
        public void TypingAndSubmittedChatProtectAgainstAutomaticUpdatesAcrossApplicationSwitches()
        {
            Enable();
            _settings.SetChatboxInterval(1);
            Press(ChatboxKeys.Y);
            Press(ChatboxKeys.Outside | ChatboxKeys.Enter);
            Press(ChatboxKeys.Outside | ChatboxKeys.Escape);
            _publisher.Pause.Update(ChatboxKeys.Outside);
            Clock.Advance(60_000);
            Change(ActivityKind.Building);
            Assert.That(_publisher.Status(_snapshot, true), Is.EqualTo(ChatboxStatus.Typing));
            Assert.That(_publisher.Send(_snapshot, true, false), Is.False);

            Press(ChatboxKeys.Enter);
            _publisher.Pause.Update(ChatboxKeys.Outside);
            Change(ActivityKind.Uploading);
            Clock.ShiftWallClock(60_000);
            Clock.Advance(9_999);
            Assert.That(_publisher.Status(_snapshot, true), Is.EqualTo(ChatboxStatus.Grace));
            Assert.That(_publisher.Send(_snapshot, true, false), Is.False);
            Assert.That(_publisher.LastSentUtc, Is.Null);
            Clock.Advance(1);
            Assert.That(_publisher.Status(_snapshot, true), Is.EqualTo(ChatboxStatus.Ready));
            Assert.That(_publisher.Send(_snapshot, true, false), Is.True);
            Assert.That(_sender.Messages, Has.Count.EqualTo(1));
            Assert.That(_sender.Messages[0], Does.Contain("アップロード中"));
        }

        [Test]
        public void GraceRestartsOnlyWhenAnotherChatIsSubmitted()
        {
            Enable();
            Press(ChatboxKeys.Y);
            Press(ChatboxKeys.Enter);
            Clock.Advance(5_000);
            Press(ChatboxKeys.Y);
            Assert.That(_publisher.Status(_snapshot, true), Is.EqualTo(ChatboxStatus.Typing));
            Press(ChatboxKeys.Enter);
            Clock.Advance(5_000);
            Press(ChatboxKeys.Enter);
            Press(ChatboxKeys.Escape);
            Clock.Advance(4_999);
            Assert.That(_publisher.Send(_snapshot, true, false), Is.False);
            Clock.Advance(1);
            Assert.That(_publisher.Send(_snapshot, true, false), Is.True);
        }

        [Test]
        public void EscapeCancelsTypingWithoutStartingGrace()
        {
            Enable();
            Press(ChatboxKeys.Y);
            Assert.That(_publisher.Send(_snapshot, true, false), Is.False);
            Press(ChatboxKeys.Escape);
            Assert.That(_publisher.Status(_snapshot, true), Is.EqualTo(ChatboxStatus.Ready));
            Assert.That(_publisher.Send(_snapshot, true, false), Is.True);
        }

        [Test]
        public void ReturningFromIdleProtectsTheFullGracePeriodEvenIfTypingIsAboutToExpire()
        {
            Enable();
            Press(ChatboxKeys.Y);
            Clock.Advance(119_000);
            _publisher.Pause.ResumeFromIdle();
            Clock.Advance(9_999);
            Assert.That(_publisher.Send(_snapshot, true, false), Is.False);
            Assert.That(_publisher.Send(_snapshot, true, true), Is.True, "明示的な手動送信は許可する");
            Clock.Advance(1);
            Assert.That(_publisher.Status(_snapshot, true), Is.EqualTo(ChatboxStatus.Ready));
        }

        [Test]
        public void TypingExpiresAfterTwoMinutesWithoutSubmission()
        {
            Enable();
            Press(ChatboxKeys.Y);
            Clock.Advance(119_999);
            Assert.That(_publisher.Send(_snapshot, true, false), Is.False);
            Clock.Advance(1);
            Press(ChatboxKeys.Enter);
            Assert.That(_publisher.Status(_snapshot, true), Is.EqualTo(ChatboxStatus.Ready));
            Assert.That(_publisher.Send(_snapshot, true, false), Is.True);
        }

        [Test]
        public void OnChangeKeepsLastPublishedActivityAcrossChatPause()
        {
            Enable(ChatboxMode.OnChange);
            Assert.That(_publisher.Send(_snapshot, true, false), Is.True);
            Press(ChatboxKeys.Y);
            Clock.Advance(10_000);
            Change(ActivityKind.Building);
            Assert.That(_publisher.Send(_snapshot, true, false), Is.False);
            Press(ChatboxKeys.Enter);
            Assert.That(_publisher.Send(_snapshot, true, false), Is.False);
            Clock.Advance(10_000);
            Change(ActivityKind.Material);
            Assert.That(_publisher.Send(_snapshot, true, false), Is.False);
            Change(ActivityKind.Uploading);
            Assert.That(_publisher.Send(_snapshot, true, false), Is.True);
            Assert.That(_sender.Messages, Has.Count.EqualTo(2));
        }

        [Test]
        public void ManualSendBypassesChatPauseButStillRequiresPermission()
        {
            Enable();
            Press(ChatboxKeys.Y);
            Assert.That(_publisher.Send(_snapshot, true, true), Is.True);
            Press(ChatboxKeys.Enter);
            Assert.That(_publisher.Send(_snapshot, true, true), Is.True);
            Assert.That(_publisher.Send(_snapshot, false, true), Is.False);
            _settings.SetProject(SettingKeys.Privacy, PrivacyMode.Stopped);
            Assert.That(_publisher.Send(_snapshot, true, true), Is.False);
            _settings.ClearProject(SettingKeys.Privacy);
            _settings.SetGlobal(SettingKeys.ConsentChatbox, false);
            Assert.That(_publisher.Send(_snapshot, true, true), Is.False);
            Assert.That(_sender.Messages, Has.Count.EqualTo(2));
        }

        [Test]
        public void OnChangeIgnoresTimerAndCoalescesRapidChanges()
        {
            Enable(ChatboxMode.OnChange);
            _settings.SetGlobal(SettingKeys.ChatboxIntervalSeconds, 1);
            Assert.That(_publisher.Send(_snapshot, true, false), Is.True);
            Clock.Advance(2_000);
            Change(ActivityKind.Building);
            Assert.That(_publisher.Send(_snapshot, true, false), Is.False);
            Clock.Advance(3_000);
            Change(ActivityKind.Uploading);
            Assert.That(_publisher.Send(_snapshot, true, false), Is.True);
            Assert.That(_sender.Messages[1], Does.Contain("アップロード中").And.Contain("00:00:05"));
            Clock.Advance(60_000);
            Assert.That(_publisher.Send(_snapshot, true, false), Is.False);
            _settings.SetGlobal(SettingKeys.ShowActivity, false);
            Assert.That(_publisher.Send(_snapshot, true, false), Is.True);
            Change(ActivityKind.Lighting);
            Clock.Advance(60_000);
            Assert.That(_publisher.Send(_snapshot, true, false), Is.False, "非公開の作業の変化で再送しない");
        }

        [Test]
        public void ModernTimerUpdatesEverySecondAcrossMinuteBoundaryWhenConfigured()
        {
            Enable();
            _settings.SetGlobal(SettingKeys.ChatboxIntervalSeconds, 1);
            Clock.Advance(58_000);
            foreach (var elapsed in new[] { "00:00:58", "00:00:59", "00:01:00", "00:01:01" })
            {
                Assert.That(_publisher.Send(_snapshot, true, false), Is.True);
                Assert.That(_sender.Messages[_sender.Messages.Count - 1], Does.EndWith(elapsed));
                Clock.Advance(999);
                Assert.That(_publisher.Send(_snapshot, true, false), Is.False);
                Clock.Advance(1);
            }
            Assert.That(_sender.Messages, Has.Count.EqualTo(4));
        }

        [Test]
        public void VariableEditorWorkDoesNotSkipTheNextOneSecondTick()
        {
            Enable(ChatboxMode.Periodic);
            _settings.SetGlobal(SettingKeys.ChatboxIntervalSeconds, 1);
            var first = Clock.Stamp;
            Clock.Advance(25);
            Assert.That(_publisher.Send(_snapshot, true, false, first), Is.True);
            Clock.Advance(975);
            Assert.That(_publisher.Send(_snapshot, true, false, Clock.Stamp), Is.True);
            Assert.That(_sender.Messages[1], Does.EndWith("00:00:01"));
        }

        [Test]
        public void FiveSecondDefaultUsesMonotonicTimeAndStopsOnOptOut()
        {
            Enable();
            Assert.That(_publisher.Send(_snapshot, true, false), Is.True);
            Clock.Advance(4_999);
            Clock.ShiftWallClock(30_000);
            Assert.That(_publisher.Send(_snapshot, true, false), Is.False);
            Clock.Advance(1);
            Assert.That(_publisher.Send(_snapshot, true, false), Is.True);
            Assert.That(_sender.Messages[1], Is.EqualTo(_publisher.Preview(_snapshot)));
            _settings.SetGlobal(SettingKeys.ConsentChatbox, false);
            Clock.Advance(60_000);
            Assert.That(_publisher.Send(_snapshot, true, false), Is.False);
            Assert.That(_sender.Messages.Count, Is.EqualTo(2));
        }

        [TestCase(0, 1)]
        [TestCase(17, 17)]
        [TestCase(30, 30)]
        [TestCase(31, 30)]
        public void PeriodicIntervalIsSavedAndBounded(int configured, int seconds)
        {
            Enable();
            _settings.SetGlobal(SettingKeys.ChatboxIntervalSeconds, configured);
            Assert.That(new SettingsStore(Data).Get(SettingKeys.ChatboxIntervalSeconds), Is.EqualTo(seconds));
            Assert.That(_publisher.Send(_snapshot, true, false), Is.True);
            Clock.Advance(seconds * 1000 - 1);
            Assert.That(_publisher.Send(_snapshot, true, false), Is.False);
            Clock.Advance(1);
            Assert.That(_publisher.Send(_snapshot, true, false), Is.True);
            Assert.That(_sender.Messages, Has.Count.EqualTo(2));
        }

        [Test]
        public void IntervalChangesApplyToTheLastSendWithoutRestarting()
        {
            Enable();
            Assert.That(_publisher.Send(_snapshot, true, false), Is.True);
            Clock.Advance(2_000);
            _settings.SetGlobal(SettingKeys.ChatboxIntervalSeconds, 2);
            Assert.That(_publisher.Send(_snapshot, true, false), Is.True);
            _settings.SetGlobal(SettingKeys.ChatboxIntervalSeconds, 30);
            Clock.Advance(29_999);
            Assert.That(_publisher.Send(_snapshot, true, false), Is.False);
            Clock.Advance(1);
            Assert.That(_publisher.Send(_snapshot, true, false), Is.True);
            Assert.That(_sender.Messages[2], Does.EndWith("00:00:32"));
        }

        [Test]
        public void ReloadKeepsRemainingPeriodicIntervalAndLastSuccessfulTime()
        {
            Enable();
            _settings.SetChatboxInterval(30);
            var sentAt = Clock.UtcNow;
            Assert.That(_publisher.Send(_snapshot, true, false), Is.True);
            Clock.Advance(2_000);
            var saved = _publisher.Save();
            Clock.Advance(5_000);
            Clock.ShiftWallClock(60_000);
            _publisher = new ChatboxPublisher(_settings, Clock, _sender);
            _publisher.Restore(saved);
            Assert.That(_publisher.LastSentUtc, Is.EqualTo(sentAt));
            Assert.That(_publisher.Send(_snapshot, true, false), Is.False);
            Clock.Advance(22_999);
            Assert.That(_publisher.Send(_snapshot, true, false), Is.False);
            Clock.Advance(1);
            Assert.That(_publisher.Send(_snapshot, true, false), Is.True);
            Assert.That(_sender.Messages, Has.Count.EqualTo(2));
        }

        [Test]
        public void ReloadKeepsOnlyPublishedClassificationThroughProjectLoading()
        {
            Enable(ChatboxMode.OnChange);
            _snapshot.ProjectName = "Secret";
            _settings.SetGlobal(SettingKeys.ShowActivity, false);
            Change(ActivityKind.Compiling);
            Assert.That(_publisher.Send(_snapshot, true, false), Is.True);
            var saved = _publisher.Save();
            foreach (var value in Json.ParseObject(saved).Values)
                Assert.That(value is long || value is bool, Is.True, "本文やプロジェクト名を引き継がない");

            var settings = new SettingsStore(Data);
            _publisher = new ChatboxPublisher(settings, Clock, _sender);
            _publisher.Restore(saved);
            Assert.That(_publisher.Send(_snapshot, true, false), Is.False);
            settings.OpenProject(NewId());
            Change(ActivityKind.ProjectLoading);
            Assert.That(_publisher.Send(_snapshot, true, false), Is.False);
            Clock.Advance(10_000);
            Change(ActivityKind.Material);
            Assert.That(_publisher.Send(_snapshot, true, false), Is.False, "非公開の作業の違いで再送しない");
            settings.SetGlobal(SettingKeys.ShowActivity, true);
            Assert.That(_publisher.Send(_snapshot, true, false), Is.True);
            Assert.That(_sender.Messages, Has.Count.EqualTo(2));
        }

        [Test]
        public void ReloadKeepsOnChangeRetryForFailedAttemptAtSameActivity()
        {
            Enable(ChatboxMode.OnChange);
            var sentAt = Clock.UtcNow;
            Assert.That(_publisher.Send(_snapshot, true, false), Is.True);
            Clock.Advance(10_000);
            _sender.Fail = true;
            Assert.That(_publisher.Send(_snapshot, true, true), Is.False);
            var saved = _publisher.Save();
            _publisher = new ChatboxPublisher(_settings, Clock, _sender);
            _publisher.Restore(saved);
            _sender.Fail = false;
            Clock.Advance(4_999);
            Assert.That(_publisher.Status(_snapshot, true), Is.EqualTo(ChatboxStatus.Failed));
            Assert.That(_publisher.LastSentUtc, Is.EqualTo(sentAt));
            Assert.That(_publisher.Send(_snapshot, true, false), Is.False);
            Clock.Advance(1);
            Assert.That(_publisher.Send(_snapshot, true, false), Is.True);
            Assert.That(_publisher.LastSentUtc, Is.EqualTo(Clock.UtcNow));
            Assert.That(_sender.Messages, Has.Count.EqualTo(3));
        }

        [Test]
        public void MissingOrInvalidReloadDataDoesNotBlockFirstSend()
        {
            Enable();
            Assert.That(_publisher.Save(), Is.Empty);
            _publisher.Restore("");
            _publisher.Restore("{");
            _publisher.Restore("{\"attemptedAt\":9223372036854775807}");
            Assert.That(_publisher.Send(_snapshot, true, false), Is.True);
        }

        [Test]
        public void OnChangeFailureDoesNotSetSentTimeOrRetryEveryTick()
        {
            Enable(ChatboxMode.OnChange);
            _sender.Fail = true;
            Assert.That(_publisher.Send(_snapshot, true, false), Is.False);
            Assert.That(_publisher.Status(_snapshot, true), Is.EqualTo(ChatboxStatus.Failed));
            Assert.That(_publisher.LastSentUtc, Is.Null);
            Clock.Advance(1000);
            _sender.Fail = false;
            Assert.That(_publisher.Send(_snapshot, true, false), Is.False);
            Clock.Advance(4000);
            Assert.That(_publisher.Send(_snapshot, true, false), Is.True);
            Assert.That(_publisher.LastSentUtc, Is.EqualTo(Clock.UtcNow));
        }
    }
}
