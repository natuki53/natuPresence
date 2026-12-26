using System;
using System.IO;
using System.Linq;
using System.Threading;
using Natu.Presence.Chatbox;
using Natu.Presence.Coordination;
using Natu.Presence.Discord;
using Natu.Presence.Projects;
using Natu.Presence.Settings;
using Natu.Presence.Storage;
using Natu.Presence.UI;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Natu.Presence.Tests
{
    /// <summary>同意から送信・記録・終了までを、Discord の代わりと一時フォルダーを使って通しで確かめる。</summary>
    internal sealed class RuntimeTests : TemporaryDataTest
    {
        private static readonly string[] StateKeys = { "instance", "startedUtc", "tracker", "lastInteraction", "activeBuildTarget" };

        private FakeDiscord _discord;
        private FakeChatbox _chatbox;
        private PresenceRuntime _runtime;
        private PresenceRuntime _previous;
        private string _projectRoot;

        [SetUp]
        public void SetUp()
        {
            ClearState();
            _discord = new FakeDiscord();
            _chatbox = new FakeChatbox();
            _projectRoot = Path.Combine(Folder, "TestProject");
            Directory.CreateDirectory(_projectRoot);
            _previous = PresenceRuntime.Current;
        }

        [TearDown]
        public void TearDown()
        {
            _runtime?.Dispose();
            PresenceRuntime.Current = _previous;
            ClearState();
        }

        private static void ClearState()
        {
            foreach (var key in StateKeys) SessionState.EraseString(Product.Name + "." + key);
            SessionState.EraseBool(Product.Name + ".manualConnect");
            SessionState.EraseString(Product.Name + ".chatPauseUntil");
            SessionState.EraseBool(Product.Name + ".chatTyping");
            SessionState.EraseString(Product.Name + ".chatDelivery");
            SessionState.EraseBool(Product.Name + ".chatWasIdle");
        }

        private PresenceRuntime Launch(IRpcConnector connector = null, Func<ChatboxKeys> readKeys = null)
        {
            _runtime = new PresenceRuntime(Data, Clock, connector ?? _discord, _projectRoot, _chatbox,
                readKeys ?? (() => ChatboxKeys.Outside));
            _runtime.Start();
            return _runtime;
        }

        private void Pump(Func<bool> until, string message) => Wait.Until(() =>
        {
            Clock.Advance(1000);
            _runtime.Update();
            return until();
        }, message);

        private void Consent(bool share, bool track)
        {
            _runtime.Settings.SaveConsent(share, track);
            Pump(() => _runtime.Project != null, "project is identified");
        }

        private HistoryTotals ReadTotals()
        {
            using (var store = OpenStore()) return store.GetTotals();
        }

        [Test]
        public void DoesNothingBeforeConsent()
        {
            Launch();
            for (var i = 0; i < 30; i++)
            {
                Clock.Advance(1000);
                _runtime.Update();
            }
            Assert.That(_runtime.IsActive || _runtime.IsTracking, Is.False);
            Assert.That(_discord.Attempts, Is.Zero);
            Assert.That(Directory.Exists(Data.Root), Is.False, "データフォルダーも作らない");
            Assert.That(File.Exists(ProjectIdentityService.MarkerFile(_projectRoot)), Is.False, "プロジェクトも変更しない");
        }

        [Test]
        public void DecliningEverythingKeepsItOff()
        {
            Launch();
            _runtime.Settings.SaveConsent(false, false);
            Clock.Advance(10_000);
            _runtime.Update();
            Assert.That(_runtime.IsActive, Is.False);
            Assert.That(File.Exists(Data.HistoryFile), Is.False);
            Assert.That(_discord.Attempts, Is.Zero);
        }

        [Test]
        public void ChatboxOnlyUsesTheSelectedPresetAndRespectsManualMode()
        {
            Launch();
            _runtime.Settings.SetGlobal(SettingKeys.ChatboxSending, ChatboxMode.Manual);
            ConsentView.Save(_runtime, false, false, Assert.Fail, chatbox: true);
            Pump(() => _runtime.ChatboxState == ChatboxStatus.Manual, "manual chatbox ready");
            _runtime.Operations.Begin(ActivityKind.Building, Clock.Stamp, null, 60_000);
            _runtime.Settings.SetGlobal(SettingKeys.PresenceLanguage, DisplayLanguage.Japanese);
            Work(12);
            Assert.That(_chatbox.Messages, Is.Empty);
            Assert.That(_runtime.ComposeChatboxPreview(), Does.StartWith("────  UNITY").And.Contain("ビルド中"));
            _runtime.Settings.SetGlobal(SettingKeys.ChatboxDesign, ChatboxPreset.Cyber);
            Assert.That(_runtime.SendChatboxNow(), Is.True);
            Assert.That(_chatbox.Messages.Single(), Is.EqualTo(_runtime.ComposeChatboxPreview()).And.StartWith("[ UNITY : 作業中 ]"));
            Assert.That(_runtime.LastChatboxSentUtc, Is.EqualTo(Clock.UtcNow));
            var saved = new SettingsStore(Data);
            Assert.That(saved.Get(SettingKeys.ChatboxDesign), Is.EqualTo(ChatboxPreset.Cyber));
            saved.SetGlobal(SettingKeys.ConsentChatbox, false);
            Assert.That(_runtime.SendChatboxNow(), Is.False);
            Assert.That(_chatbox.Messages.Count, Is.EqualTo(1));
            Assert.That(_discord.Attempts, Is.Zero);
            Assert.That(_runtime.IsTracking, Is.False);
        }

        private void StartAutomaticChatbox(Func<ChatboxKeys> readKeys = null)
        {
            Launch(readKeys: readKeys);
            _runtime.Settings.SetChatboxInterval(1);
            _runtime.Settings.SaveConsent(false, false, chatbox: true);
            Pump(() => _chatbox.Messages.Count > 0, "first automatic message");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ExternalChatboxOptOutStopsTheNextSendEvenWhenBuildEndsBeforeTick(bool duringBuild)
        {
            StartAutomaticChatbox();
            Clock.Advance(6_000);
            _runtime.Update(); // 次の設定の定期確認まで 5 秒
            if (duringBuild) _runtime.Operations.Begin(ActivityKind.Building, Clock.Stamp, null, 60_000);
            var sent = _chatbox.Messages.Count;
            new SettingsStore(Data).SetGlobal(SettingKeys.ConsentChatbox, false);
            if (duringBuild)
            {
                Clock.Advance(12_000);
                _runtime.Operations.End(ActivityKind.Building, Clock.Stamp);
            }
            else Work(4);
            Assert.That(_runtime.ChatboxState, Is.EqualTo(ChatboxStatus.Off));
            Assert.That(_chatbox.Messages.Count, Is.EqualTo(sent));
        }

        [Test]
        public void OtherEditorCanRestrictAutomaticSharingBeforeTheNextSettingsPoll()
        {
            StartAutomaticChatbox();
            var sent = _chatbox.Messages.Count;
            var other = new SettingsStore(Data);
            other.SetGlobal(SettingKeys.ChatboxSending, ChatboxMode.Manual);
            Work(1);
            Assert.That(_runtime.ChatboxState, Is.EqualTo(ChatboxStatus.Manual));
            other.SetGlobal(SettingKeys.Privacy, PrivacyMode.Stopped);
            other.SetChatboxInterval(1);
            Work(1);
            Assert.That(_runtime.ChatboxState, Is.EqualTo(ChatboxStatus.Private));
            Assert.That(_runtime.SendChatboxNow(), Is.False);
            Assert.That(_chatbox.Messages.Count, Is.EqualTo(sent));
        }

        [Test]
        public void ChatboxChecksForHandoffBeforeBothAutomaticAndManualDelivery()
        {
            StartAutomaticChatbox();
            var sent = _chatbox.Messages.Count;
            using (var other = LeaseBoard.Open(Data))
            {
                Clock.Advance(1000);
                Assert.That(other.Claim("other", Clock.Stamp, Clock.Stamp).Owned, Is.True);
                _runtime.Update();
                Assert.That(_runtime.ChatboxState, Is.EqualTo(ChatboxStatus.OtherProject));
                Assert.That(_runtime.SendChatboxNow(), Is.False);
                Assert.That(other.IsHolder("other", Clock.Stamp), Is.True);
                Assert.That(_chatbox.Messages.Count, Is.EqualTo(sent));
            }
        }

        [TestCase(182_000, ActivityKind.Waiting)]
        [TestCase(302_000, ActivityKind.Away)]
        public void ReturningFromIdleProtectsChatForTenSecondsWithoutMonitoringWhileIdle(int idleMs, ActivityKind kind)
        {
            var reads = 0;
            StartAutomaticChatbox(() => { Interlocked.Increment(ref reads); return ChatboxKeys.None; });
            Wait.Until(() => Volatile.Read(ref reads) > 0, "watching");
            var sent = _chatbox.Messages.Count;
            Clock.Advance(idleMs);
            // テスト用の時計だけを数分進めたので、通常は別スレッドで更新される権利をここで更新する。
            using (var board = LeaseBoard.Open(Data))
                Assert.That(board.Claim(SessionState.GetString(Product.Name + ".instance", ""), Clock.Stamp, Clock.Stamp).Owned, Is.True);
            _runtime.Update();
            Assert.That(_runtime.Snapshot.Activity.Kind, Is.EqualTo(kind));
            Assert.That(_runtime.ChatboxState, Is.EqualTo(ChatboxStatus.Idle));
            var before = Volatile.Read(ref reads);
            Thread.Sleep(80);
            Assert.That(Volatile.Read(ref reads), Is.EqualTo(before));
            Work(1);
            Assert.That(_runtime.ChatboxState, Is.EqualTo(ChatboxStatus.Grace));
            Work(9);
            Assert.That(_chatbox.Messages.Count, Is.EqualTo(sent));
            Work(1);
            Assert.That(_chatbox.Messages.Count, Is.EqualTo(sent + 1));
        }

        [TestCase(ChatboxMode.Periodic)]
        [TestCase(ChatboxMode.OnChange)]
        public void DomainReloadKeepsChatboxIntervalAndLastPublishedActivity(ChatboxMode mode)
        {
            Launch();
            _runtime.Settings.SetChatboxInterval(30);
            _runtime.Settings.SetGlobal(SettingKeys.ChatboxSending, mode);
            _runtime.Settings.SetGlobal(SettingKeys.ShowActivity, false);
            _runtime.Settings.SaveConsent(false, false, chatbox: true);
            Pump(() => _chatbox.Messages.Count > 0, "before reload");
            var sent = _runtime.LastChatboxSentUtc;
            _runtime.Shutdown(true);
            Launch();
            Wait.Until(() =>
            {
                _runtime.Update();
                return _runtime.Project != null && _runtime.IsActiveProject;
            }, "active after reload");
            Work(6);
            Assert.That(_runtime.ChatboxState, Is.EqualTo(ChatboxStatus.Ready));
            Assert.That(_runtime.LastChatboxSentUtc, Is.EqualTo(sent));
            Assert.That(_chatbox.Messages.Count, Is.EqualTo(1));
        }

        [Test]
        public void ChatboxProtectsManualMessagesThroughBuildsAndDomainReload()
        {
            var keys = 0;
            ChatboxKeys Read() => (ChatboxKeys)Volatile.Read(ref keys);
            StartAutomaticChatbox(Read);
            var sent = _chatbox.Messages.Count;
            Volatile.Write(ref keys, (int)ChatboxKeys.Y);
            Wait.Until(() => _runtime.ChatboxState == ChatboxStatus.Typing, "pause while typing");
            _runtime.Operations.Begin(ActivityKind.Building, Clock.Stamp, null, 60_000);
            Work(4);
            _runtime.Operations.End(ActivityKind.Building, Clock.Stamp);
            Assert.That(_chatbox.Messages.Count, Is.EqualTo(sent));
            Volatile.Write(ref keys, (int)ChatboxKeys.Enter);
            Wait.Until(() => _runtime.ChatboxState == ChatboxStatus.Grace, "wait after sending");
            Volatile.Write(ref keys, 0);
            _runtime.Shutdown(true);
            Launch(readKeys: Read);
            Work(9);
            Assert.That(_chatbox.Messages.Count, Is.EqualTo(sent), "スクリプトの再読み込みで猶予を取り消さない");
            Pump(() => _chatbox.Messages.Count > sent, "resumes after grace");
        }

        [Test]
        public void ChatKeysAreCheckedOnlyWhileAutomaticSharingIsAllowed()
        {
            var reads = 0;
            Launch(readKeys: () =>
            {
                Interlocked.Increment(ref reads);
                return ChatboxKeys.None;
            });
            Consent(false, true);
            Work(6);
            _runtime.Settings.SetGlobal(SettingKeys.ChatboxSending, ChatboxMode.Manual);
            _runtime.Settings.SetGlobal(SettingKeys.ConsentChatbox, true);
            Work(10);
            Assert.That(Volatile.Read(ref reads), Is.Zero);
            _runtime.Settings.SetChatboxInterval(1);
            Wait.Until(() => Volatile.Read(ref reads) > 0, "monitor starts");
            _runtime.Settings.SetProject(SettingKeys.Privacy, PrivacyMode.Stopped);
            var paused = Volatile.Read(ref reads);
            Work(10);
            Assert.That(Volatile.Read(ref reads), Is.EqualTo(paused));
            _runtime.Settings.ClearProject(SettingKeys.Privacy);
            Wait.Until(() => Volatile.Read(ref reads) > paused, "monitor restarts");
            _runtime.Settings.SetGlobal(SettingKeys.ConsentChatbox, false);
            var stopped = Volatile.Read(ref reads);
            Work(10);
            Assert.That(Volatile.Read(ref reads), Is.EqualTo(stopped));
        }

        [Test]
        public void ChatboxOptInIsIndependentAndNeverSendsOnShutdown()
        {
            Launch();
            Consent(false, true);
            Work(10);
            Assert.That(_chatbox.Messages, Is.Empty);
            _runtime.Settings.SetGlobal(SettingKeys.ConsentChatbox, true);
            _runtime.Settings.SetGlobal(SettingKeys.PresencePaused, true);
            Pump(() => _chatbox.Messages.Count > 0, "first chatbox message");
            _runtime.Settings.SaveConsent(false, true);
            Assert.That(_runtime.Settings.MayUseChatbox, Is.True);
            _runtime.Settings.SetProject(SettingKeys.Privacy, PrivacyMode.Stopped);
            Work(12);
            Assert.That(_runtime.SendChatboxNow(), Is.False);
            Assert.That(_runtime.IsTracking, Is.True);
            _runtime.Settings.SetProject(SettingKeys.Privacy, PrivacyMode.Normal);
            _runtime.Dispose();
            Assert.That(_runtime.SendChatboxNow(), Is.False);
            Assert.That(_chatbox.Messages.Count, Is.EqualTo(1));
        }

        [TestCase(DisplayLanguage.Japanese)]
        [TestCase(DisplayLanguage.English)]
        public void ChatboxPageSwitchesAllSixPresetsWhileOff(DisplayLanguage language)
        {
            Launch();
            _runtime.Settings.SaveConsent(false, false);
            var text = Localization.Localizer.For(language);
            var page = new ChatboxPage(_runtime, text, Assert.Fail);
            // パネルに取り付けて初めて DropdownField から変更イベントが届く。
            var window = SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null
                ? null : ScriptableObject.CreateInstance<PresenceWindow>();
            try
            {
                window?.ShowUtility();
                window?.rootVisualElement.Add(page);
                page.Refresh();
                var designs = page.Query<DropdownField>().ToList().Single(f => f.label == text.Get("chatbox.preset"));
                Assert.That(designs.value, Is.EqualTo("Modern"));
                Assert.That(designs.choices, Is.EqualTo(Enum.GetNames(typeof(ChatboxPreset))));
                Assert.That(page.Query<DropdownField>().ToList(), Has.Count.EqualTo(2));
                var interval = page.Query<DropdownField>().ToList().Single(f => f.label == text.Get("chatbox.interval"));
                Assert.That(interval.value, Is.EqualTo(text.Format("chatbox.interval.seconds", 5)));
                Assert.That(interval.tooltip, Is.Not.Empty);
                Assert.That(interval.choices.Take(30), Is.EqualTo(Enumerable.Range(1, 30).Select(s => text.Format("chatbox.interval.seconds", s))));
                foreach (var sending in new[] { ChatboxMode.Manual, ChatboxMode.OnChange, ChatboxMode.Periodic })
                {
                    var expected = sending == ChatboxMode.Periodic ? text.Format("chatbox.interval.seconds", 19) : text.Get("chatbox.mode." + sending);
                    if (window != null) interval.value = expected;
                    else if (sending == ChatboxMode.Periodic) _runtime.Settings.SetChatboxInterval(19);
                    else _runtime.Settings.SetGlobal(SettingKeys.ChatboxSending, sending);
                    page.Refresh();
                    Assert.That(_runtime.Settings.Get(SettingKeys.ChatboxSending), Is.EqualTo(sending));
                    Assert.That(interval.value, Is.EqualTo(expected));
                }
                Assert.That(_runtime.Settings.Get(SettingKeys.ChatboxIntervalSeconds), Is.EqualTo(19));
                Assert.That(page.Q<Label>(className: "np-paragraph"), Is.Null);
                Assert.That(page.Query<Toggle>().ToList().Count(t => !string.IsNullOrEmpty(t.label)), Is.EqualTo(1));
                _runtime.Settings.SetGlobal(SettingKeys.PresenceLanguage, language);
                var preview = page.Q<Label>(className: "np-chatbox-preview");
                foreach (var enabled in new[] { false, true })
                {
                    _runtime.Settings.SetGlobal(SettingKeys.ShowActivity, enabled);
                    page.Refresh();
                    Assert.That(preview.text.Contains(text.Get("activity.Material")), Is.EqualTo(enabled));
                    Assert.That(preview.text, Does.Contain("01:23:45"));
                }
                Assert.That(preview.text, Does.StartWith("────  UNITY").And.Contain("01:23:45"));
                foreach (var name in designs.choices)
                {
                    if (window != null) designs.value = name;
                    else _runtime.Settings.SetGlobal(SettingKeys.ChatboxDesign, (ChatboxPreset)Enum.Parse(typeof(ChatboxPreset), name));
                    page.Refresh();
                    Assert.That(designs.value, Is.EqualTo(name));
                    Assert.That(_runtime.Settings.Get(SettingKeys.ChatboxDesign).ToString(), Is.EqualTo(name));
                    Assert.That(preview.text, Is.EqualTo(_runtime.ComposeChatboxPreview()));
                }
                Assert.That(_runtime.IsActive, Is.False);
                Assert.That(page.Q<Button>().enabledSelf, Is.False);
                Assert.That(_chatbox.Messages, Is.Empty);
            }
            finally { window?.Close(); }
        }

        [Test]
        public void ConnectsWithoutEnteringAnIdAcrossProjects()
        {
            Launch();
            ConsentView.Save(_runtime, true, false, Assert.Fail);
            Pump(() => _discord.Payloads.Count > 0, "presence is sent");
            Assert.That(_discord.Sent[0].Body, Is.EqualTo(RpcMessages.Handshake(Product.DiscordApplicationId)));
            Assert.That(_runtime.Settings.GetGlobal(SettingKeys.ApplicationId), Is.Empty);
            Assert.That(_discord.Payloads[0], Does.Contain("\"name\":\"Unity"));
            Assert.That(_discord.Payloads[0], Does.Contain("TestProject"));
            Assert.That(File.ReadAllText(Data.SettingsFile), Does.Not.Contain(SettingKeys.ApplicationId.Name));
            var text = Localization.Localizer.For(DisplayLanguage.Japanese);
            Assert.That(PresenceWindow.StatusText(_runtime, text), Is.EqualTo(text.Get("discord.Connected")));
            _runtime.Dispose();

            // Unity を開き直し、別のプロジェクトで起動した状態。画面を開かず、何も操作しない。
            ClearState();
            _discord = new FakeDiscord();
            _projectRoot = Path.Combine(Folder, "AnotherProject");
            Directory.CreateDirectory(_projectRoot);
            Launch();
            Pump(() => _discord.Payloads.Any(p => p.Contains("\"activity\"")), "presence is sent again");
            Assert.That(_discord.Sent[0].Body, Is.EqualTo(RpcMessages.Handshake(Product.DiscordApplicationId)));
        }

        [Test]
        public void SharesProjectOnlyWhenSelectedAndRespectsProjectOverrides()
        {
            Launch();
            _runtime.Settings.SetGlobal(SettingKeys.PresenceLanguage, DisplayLanguage.Japanese);
            ConsentView.Save(_runtime, true, false, Assert.Fail, showProjectName: true);
            Pump(() => _discord.Payloads.Count > 0, "first activity");
            Assert.That(_discord.Payloads[0], Does.Contain("\"state\":\"プロジェクト : TestProject\""));
            _runtime.Settings.SetProject(SettingKeys.ShowProjectName, false);
            Assert.That(_runtime.ComposePreview().State, Is.Null);
        }

        [Test]
        public void KeepsCustomIdUntilCleared()
        {
            Launch();
            _runtime.Settings.SetGlobal(SettingKeys.ApplicationId, " " + DiscordTests.TestApplicationId + " ");
            ConsentView.Save(_runtime, true, false, Assert.Fail);
            Pump(() => _discord.Payloads.Count > 0, "custom app connected");
            Assert.That(_discord.Sent[0].Body, Is.EqualTo(RpcMessages.Handshake(DiscordTests.TestApplicationId)));
            Assert.That(_discord.Payloads[0], Does.Not.Contain("\"name\":"));

            _runtime.Settings.SetGlobal(SettingKeys.ApplicationId, "  ");
            Pump(() => _discord.Connections == 2 && _runtime.DiscordStatus == RpcStatus.Connected, "default app connected");
            Assert.That(_discord.Sent[0].Body, Is.EqualTo(RpcMessages.Handshake(Product.DiscordApplicationId)));
        }

        [Test]
        public void InvalidCustomIdDoesNotFallBackToDefault()
        {
            Launch();
            _runtime.Settings.SetGlobal(SettingKeys.ApplicationId, "123");
            Consent(true, false);
            Pump(() => _runtime.IsActiveProject, "active project");
            Assert.That(_discord.Attempts, Is.Zero);
            var text = Localization.Localizer.For(DisplayLanguage.English);
            Assert.That(PresenceWindow.StatusText(_runtime, text), Is.EqualTo(text.Get("discord.NotConfigured")));
            _runtime.Settings.SetGlobal(SettingKeys.ApplicationId, "");
            Pump(() => _discord.Payloads.Count > 0, "clearing an invalid override restores sharing");
        }

        [Test]
        public void SharingOnlyDoesNotRecordTime()
        {
            Launch();
            Consent(true, false);
            Pump(() => _discord.Payloads.Count > 0, "presence is sent");
            _runtime.Dispose();
            var totals = ReadTotals();
            Assert.That((totals.Sessions, totals.WorkMs), Is.EqualTo((0, 0L)));
        }

        [Test]
        public void RecordingOnlyDoesNotContactDiscord()
        {
            Launch();
            Consent(false, true);
            Pump(() => _runtime.IsTracking && _runtime.IsActiveProject, "tracking");
            Work(60);
            _runtime.Dispose();
            Assert.That(_discord.Attempts, Is.Zero);
            Assert.That(ReadTotals().WorkMs, Is.GreaterThan(30_000));
        }

        /// <summary>毎秒操作しながら作業した状態にする。</summary>
        private void Work(int seconds)
        {
            for (var i = 0; i < seconds; i++)
            {
                Clock.Advance(1000);
                _runtime.MarkInteractionForTest();
                _runtime.Update();
                Thread.Sleep(5);
            }
        }

        [Test]
        public void WaitsForManualConnectionAndReusesUnchangedPreview()
        {
            Launch();
            _runtime.Settings.SetGlobal(SettingKeys.AutoConnect, false);
            Consent(true, false);
            for (var i = 0; i < 5; i++) Pump(() => true, "tick");
            Assert.That(_runtime.DiscordStatus, Is.EqualTo(RpcStatus.Idle));
            Assert.That(_discord.Attempts, Is.Zero);
            var first = _runtime.ComposePreview();
            Pump(() => true, "tick");
            Assert.That(_runtime.ComposePreview(), Is.SameAs(first), "変化がなければ作り直さない");
            _runtime.Settings.SetGlobal(SettingKeys.Mode, PresenceMode.Simple);
            Assert.That(_runtime.ComposePreview(), Is.Not.SameAs(first));
            _runtime.Reconnect();
            Pump(() => _discord.Payloads.Count > 0, "manual connection");
            Assert.That(_discord.Sent[0].Body, Is.EqualTo(RpcMessages.Handshake(Product.DiscordApplicationId)));
        }

        [Test]
        public void StopsAndClearsWhenPrivacyChanges()
        {
            Launch();
            Consent(true, true);
            Pump(() => _discord.Payloads.Count == 1, "shown");
            _runtime.Settings.SetGlobal(SettingKeys.Privacy, PrivacyMode.Stopped);
            Wait.Until(() => _discord.Payloads.Count == 2, "cleared");
            Assert.That(_discord.Payloads[1], Does.Not.Contain("\"activity\""));
            Assert.That(_runtime.IsTracking, Is.True, "記録は共有の設定に影響されない");
        }

        [Test]
        public void HidesPrivateProjectFromTheFirstMessage()
        {
            Launch();
            Consent(true, false);
            Pump(() => _discord.Payloads.Count == 1, "shown");
            _runtime.Settings.SetProject(SettingKeys.Privacy, PrivacyMode.Stopped);
            _runtime.Dispose();
            ClearState();

            _discord = new FakeDiscord();
            Launch();
            Pump(() => _runtime.Project != null, "project is identified");
            for (var i = 0; i < 20; i++)
            {
                Clock.Advance(1000);
                _runtime.Update();
                Thread.Sleep(5);
            }
            Assert.That(_discord.Attempts, Is.Zero);
        }

        [TestCase("resume")]
        [TestCase("hidden")]
        [TestCase("off")]
        public void RechecksPrivacyBeforeReusingPipe(string action)
        {
            using (var server = new FakeDiscordPipe())
            {
                Launch(new DiscordConnector(server.Name));
                Consent(true, false);
                // 実際の IPC は実時間で応答する。接続開始後にテスト時計を早送りすると、
                // READY を受け取る前にハンドシェイクの期限が切れてしまう。
                Pump(() => _runtime.DiscordStatus != RpcStatus.Idle, "connection started");
                Wait.Until(() => _runtime.LastSentUtc.HasValue &&
                    server.Received.Any(f => f.Opcode == RpcOpcode.Frame && f.Body.Contains("\"activity\"")), "first activity");
                var project = _runtime.Project.Id;
                var sent = _runtime.LastSentUtc;
                _runtime.Shutdown(true);
                var settings = new SettingsStore(Data);
                settings.OpenProject(project);
                if (action == "hidden") settings.SetProject(SettingKeys.Privacy, PrivacyMode.Stopped);
                if (action == "off") settings.SaveConsent(false, false);
                Launch(new DiscordConnector(server.Name));
                if (action == "resume")
                {
                    Pump(() => _runtime.DiscordStatus == RpcStatus.Connected, "resume");
                    Assert.That(_runtime.LastSentUtc, Is.EqualTo(sent));
                    Assert.That(server.Received.Count, Is.EqualTo(2));
                    _runtime.Dispose();
                    Wait.Until(() => server.Received.Last().Opcode == RpcOpcode.Close, "normal exit");
                }
                else
                {
                    Pump(() => server.Disconnections == 1, "privacy closes retained connection");
                    Assert.That(server.Received.Count, Is.EqualTo(2), "do not publish again");
                }
                Assert.That(server.Connections, Is.EqualTo(1));
            }
        }

        [Test]
        public void ContinuesSessionAcrossDomainReload()
        {
            Launch();
            Consent(true, true);
            Pump(() => _runtime.IsTracking && _runtime.IsActiveProject, "tracking");
            Work(30);
            _runtime.Shutdown(true);
            Assert.That(_discord.Payloads.Last(), Does.Not.Contain("\"activity\""), "引き継げない通信方式では表示を解除する");

            Clock.Advance(5000);
            Launch();
            Pump(() => _runtime.IsTracking && _runtime.IsActiveProject, "tracking again");
            Work(30);
            _runtime.Dispose();
            using (var store = OpenStore())
            {
                var session = store.GetSessions(null, 10, 0).Single();
                Assert.That(session.State, Is.EqualTo(SessionStatus.Closed));
                Assert.That(session.WorkMs, Is.GreaterThan(50_000));
            }
        }

        [Test]
        public void RecordsBuildTimeAndOutcome()
        {
            Launch();
            Consent(true, true);
            Pump(() => _runtime.IsTracking && _discord.Payloads.Count == 1, "started");
            Work(20);
            _runtime.Operations.Begin(ActivityKind.Building, Clock.Stamp, null, 3_600_000);
            Assert.That(_runtime.Snapshot.Activity.Kind, Is.EqualTo(ActivityKind.Building), "更新を待たずに反映する");
            Clock.Advance(15_000); // メインスレッドが止まっている間
            _runtime.ReportOutcome(WorkEventKind.Build, WorkEventOutcome.Success);
            _runtime.Operations.End(ActivityKind.Building, Clock.Stamp);
            Assert.That(_runtime.Snapshot.Activity.Kind, Is.Not.EqualTo(ActivityKind.Building));

            _runtime.Operations.Begin(ActivityKind.Uploading, Clock.Stamp, null, 3_600_000);
            Clock.Advance(1000);
            _runtime.Operations.End(ActivityKind.Uploading, Clock.Stamp); // 成功の通知がない = 失敗または中止
            Work(5);
            _runtime.Dispose();
            var totals = ReadTotals();
            Assert.That((totals.Builds, totals.Uploads), Is.EqualTo((1, 0)));
            Assert.That(totals.ProcessingMs, Is.GreaterThanOrEqualTo(16_000));
            Assert.That(totals.WorkMs, Is.LessThan(40_000));
        }

        [Test]
        public void DeletesHistoryWithoutBringingItBack()
        {
            Launch();
            Consent(false, true);
            Pump(() => _runtime.IsTracking, "tracking");
            Work(120);
            _runtime.SaveUnsavedTime();
            var deleted = false;
            _runtime.History.Changed += () => deleted = true;
            _runtime.DeleteHistory(null, e => throw e);
            Pump(() => deleted, "deleted");
            _runtime.Dispose();
            Assert.That(ReadTotals().WorkMs, Is.LessThan(60_000));
        }

        [Test]
        public void KeepsRunningWhenHistoryCannotBeOpened()
        {
            Directory.CreateDirectory(Data.HistoryFile); // ファイルを作れない状態
            Launch();
            Consent(true, true);
            Pump(() => _runtime.History.Status == HistoryStatus.Failed && _discord.Payloads.Count > 0, "presence works without history");
            Assert.That(_runtime.History.ErrorKey, Is.EqualTo("storage.error.open"));
        }

        [TestCase(DisplayLanguage.Japanese)]
        [TestCase(DisplayLanguage.English)]
        public void BuildsEveryPage(DisplayLanguage language)
        {
            Launch();
            _runtime.Settings.SetGlobal(SettingKeys.UiLanguage, language);
            Consent(true, true);
            Work(10);
            _runtime.SaveUnsavedTime();
            var text = Localization.Localizer.For(language);
            var pages = new PresencePage[]
            {
                new DashboardPage(_runtime, text), new PresenceSettingsPage(_runtime, text, _ => { }), new ProjectsPage(_runtime, text, _ => { }),
                new ChatboxPage(_runtime, text, _ => { }),
                new HistoryPage(_runtime, text), new SettingsPage(_runtime, text, _ => { }), new AboutPage(_runtime, text),
            };
            foreach (var file in new[] { "PRIVACY.md", "LICENSE.md", "THIRD_PARTY_NOTICES.md", Product.GuidePath })
            {
                var page = new UnityEngine.UIElements.VisualElement();
                DocumentWindow.Render(File.ReadAllText(Path.GetFullPath(Product.PackageRoot + "/" + file)), page);
                Assert.That(page.childCount, Is.GreaterThan(2), file);
            }
            foreach (var page in pages)
            {
                page.Refresh();
                page.Tick();
            }
            for (var i = 0; i < 20; i++)
            {
                _runtime.Update();
                Clock.Advance(1000);
                Thread.Sleep(10);
            }
            var consent = new ConsentView(_runtime, text, _ => { });
            Assert.That(consent.childCount, Is.GreaterThan(0));
            Assert.That(consent.Q<TextField>(), Is.Null);
            UnityEngine.TestTools.LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void AppliesWindowLayoutAtInitialWidthAndAfterResizing()
        {
            var root = new VisualElement();
            void Check(float width, bool narrow, bool twoColumns)
            {
                PresenceWindow.ApplyLayout(root, width);
                Assert.That(root.ClassListContains("np-narrow"), Is.EqualTo(narrow), $"navigation at {width}");
                Assert.That(root.ClassListContains("np-two-columns"), Is.EqualTo(twoColumns), $"dashboard at {width}");
            }

            Check(360, true, true);
            Check(559, true, true);
            Check(560, false, true);
            Check(759, false, true);
            Check(760, false, false);
            Check(360, true, true);
        }

        [Test]
        public void TextSurvivesOpeningAScene()
        {
            var root = new UnityEngine.UIElements.VisualElement();
            using (var font = new WindowFont())
            {
                font.Apply(root);
                var asset = root.style.unityFontDefinition.value.fontAsset;
                if (asset == null) Assert.Ignore("この環境には対象の日本語フォントがありません。");
                var japanese = asset.fallbackFontAssetTable[0];
                var characters = new string(Enumerable.Range(0x4E00, 400).Select(c => (char)c).ToArray());
                japanese.TryAddCharacters(characters);
                var count = japanese.atlasTextureCount;
                Assert.That(count, Is.GreaterThan(1));
                // フォントによっては配列がちょうど埋まるため、空き枠のある状態を必ず検査する。
                if (japanese.atlasTextures.Length == count)
                {
                    var textures = japanese.atlasTextures;
                    Array.Resize(ref textures, count + 1);
                    japanese.atlasTextures = textures;
                }
                font.Maintain();
                Assert.That(root.style.unityFontDefinition.value.fontAsset, Is.SameAs(asset));
                UnityEditor.SceneManagement.EditorSceneManager.NewScene(UnityEditor.SceneManagement.NewSceneSetup.EmptyScene);
                Assert.That(japanese.atlasTextureCount, Is.EqualTo(count));
                foreach (var item in new[] { asset, japanese })
                {
                    Assert.That(item.material != null);
                    Assert.That(item.atlasTextures.Take(item.atlasTextureCount).All(t => t != null));
                }

                UnityEngine.Object.DestroyImmediate(japanese.atlasTextures[count - 1]);
                font.Maintain();
                var rebuilt = root.style.unityFontDefinition.value.fontAsset;
                Assert.That(rebuilt, Is.Not.SameAs(asset));
                Assert.That(rebuilt != null && rebuilt.atlasTexture != null);
                Assert.That(rebuilt.fallbackFontAssetTable[0].atlasTexture != null);
            }
        }

        [Test]
        public void OfflineGuideKeepsInstructionsWithoutOnlineScreenshots()
        {
            var page = new UnityEngine.UIElements.VisualElement();
            DocumentWindow.Render("前の手順\n![画面](https://example.com/sample.png)\n次の手順", page);
            Assert.That(page.childCount, Is.EqualTo(2));
            Assert.That(((UnityEngine.UIElements.Label)page[0]).text, Is.EqualTo("前の手順"));
            Assert.That(((UnityEngine.UIElements.Label)page[1]).text, Is.EqualTo("次の手順"));
        }

        [Test]
        public void NamesAreShownAsWritten()
        {
            var page = new UnityEngine.UIElements.VisualElement();
            DocumentWindow.Render(@"`%LOCALAPPDATA%\natuPresence`", page);
            var label = (UnityEngine.UIElements.Label)page[0];
            Assert.That(label.text, Is.EqualTo(@"%LOCALAPPDATA%\natuPresence"));
            Assert.That(label.parseEscapeSequences, Is.False);
            Assert.That(label.enableRichText, Is.False);
        }
    }
}
