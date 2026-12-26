using System;
using Natu.Presence.Chatbox;
using Natu.Presence.Detection;
using Natu.Presence.Localization;
using Natu.Presence.Privacy;
using Natu.Presence.Settings;
using NUnit.Framework;

namespace Natu.Presence.Tests
{
    internal sealed class ChatboxComposerTests
    {
        private const long Started = 1_700_000_000_000;
        private const long Now = Started + 5_025_000; // 1 時間 23 分 45 秒

        private static EditorSnapshot Snapshot(ProjectKind kind, ActivityKind activity) => new EditorSnapshot
        {
            Kind = kind, Activity = new ActivitySignal(activity, Confidence.Certain), SessionStartedUtc = Started,
            ProjectName = "SecretProject", AvatarName = "SecretAvatar", WorldName = "SecretWorld", SceneName = "SecretScene",
            ObjectName = "SecretObject", UnityVersion = "SecretUnity", SdkVersion = "SecretSDK", Platform = PlatformKind.Android,
        };

        private static FakeSettings ShareNamesOnDiscord() => new FakeSettings()
            .With(SettingKeys.ShowProjectName, true).With(SettingKeys.ShowAvatarName, true).With(SettingKeys.ShowWorldName, true)
            .With(SettingKeys.ShowSceneName, true).With(SettingKeys.ShowObjectName, true)
            .With(SettingKeys.ShowUnityVersion, true).With(SettingKeys.ShowSdkVersion, true).With(SettingKeys.ShowPlatform, true);

        private static PublicContext Context(ProjectKind kind, ActivityKind activity, bool showElapsed = true) =>
            PublicContext.CreateForChatbox(Snapshot(kind, activity), new FakeSettings().With(SettingKeys.ShowElapsed, showElapsed));

        [TestCase(ChatboxPreset.Modern, "ja", ActivityKind.Material, "────  UNITY  ────\nアバター改変中\nマテリアルを調整中\n01:23:45")]
        [TestCase(ChatboxPreset.Modern, "en", ActivityKind.Material, "────  UNITY  ────\nAvatar Editing\nTweaking materials\n01:23:45")]
        [TestCase(ChatboxPreset.Minimal, "ja", ActivityKind.Material, "アバター改変中\nマテリアルを調整中\nUnity  /  01:23:45")]
        [TestCase(ChatboxPreset.Elegant, "ja", ActivityKind.Material, "────  +  ────\nアバター改変中\nマテリアルを調整中\n01h 23m 45s\n────  +  ────")]
        [TestCase(ChatboxPreset.Cute, "ja", ActivityKind.Costume, "꒰ঌ  改変中  ໒꒱\n♡  アバター\n衣装を調整中\n୨୧  1h 23m  ୨୧")]
        [TestCase(ChatboxPreset.Cute, "en", ActivityKind.Costume, "꒰ঌ  Editing  ໒꒱\n♡  Avatar\nAdjusting an outfit\n୨୧  1h 23m  ୨୧")]
        [TestCase(ChatboxPreset.Compact, "ja", ActivityKind.Material, "アバター改変中 | 01:23:45\nマテリアルを調整中")]
        [TestCase(ChatboxPreset.Cyber, "en", ActivityKind.Material, "[ UNITY : ACTIVE ]\nAVATAR  /  EDITING\n> Tweaking materials\n[ 01:23:45 ]")]
        public void FormatsEachPreset(ChatboxPreset preset, string language, ActivityKind activity, string expected)
        {
            var context = Context(ProjectKind.Avatar, activity);
            Assert.That(ChatboxComposer.Compose(context, preset, Localizer.Load(language), Now), Is.EqualTo(expected));
        }

        [Test]
        public void StoppedContextProducesNoMessage()
        {
            var settings = ShareNamesOnDiscord().With(SettingKeys.Privacy, PrivacyMode.Stopped)
                .With(SettingKeys.ShowActivity, true).With(SettingKeys.ShowElapsed, true);
            var context = PublicContext.CreateForChatbox(Snapshot(ProjectKind.Avatar, ActivityKind.Material), settings);
            Assert.That(context, Is.Null);
            Assert.That(ChatboxComposer.Compose(context, ChatboxPreset.Modern, Localizer.Load("ja"), Now), Is.Null);
        }

        [Test]
        public void GenericOnlyHidesWorkTypeDetailsAndTime()
        {
            var settings = ShareNamesOnDiscord().With(SettingKeys.Privacy, PrivacyMode.GenericOnly)
                .With(SettingKeys.Work, WorkMode.Avatar).With(SettingKeys.ShowElapsed, true).With(SettingKeys.ShowActivity, true);
            var context = PublicContext.CreateForChatbox(Snapshot(ProjectKind.Avatar, ActivityKind.Material), settings);
            Assert.That(context.Activity, Is.EqualTo(ActivityKind.GeneralEditing));
            Assert.That(context.Kind, Is.EqualTo(ProjectKind.General));
            Assert.That(context.StartedUtc, Is.Null);
            Assert.That(ChatboxComposer.Compose(context, ChatboxPreset.Compact, Localizer.Load("ja"), Now), Is.EqualTo("制作中"));
        }

        [Test]
        public void ChatboxContextNeverCarriesDiscordNamesVersionsOrTarget()
        {
            var context = PublicContext.CreateForChatbox(Snapshot(ProjectKind.Mixed, ActivityKind.Material), ShareNamesOnDiscord());
            Assert.That(context.Project, Is.Null);
            Assert.That(context.Scene, Is.Null);
            Assert.That(context.Avatar, Is.Null);
            Assert.That(context.World, Is.Null);
            Assert.That(context.Object, Is.Null);
            Assert.That(context.Unity, Is.Null);
            Assert.That(context.Sdk, Is.Null);
            Assert.That(context.Platform, Is.EqualTo(PlatformKind.Unknown));
        }

        [TestCase(true, true, Confidence.Inferred, ActivityKind.Material)]
        [TestCase(true, true, Confidence.Low, ActivityKind.WorldEditing)]
        [TestCase(true, false, Confidence.Certain, ActivityKind.WorldEditing)]
        [TestCase(false, true, Confidence.Certain, ActivityKind.WorldEditing)]
        public void UsesTheSameWorkModeAndActivityVisibilityAsDiscord(bool details, bool autoDetect,
            Confidence confidence, ActivityKind expected)
        {
            var settings = new FakeSettings().With(SettingKeys.Work, WorkMode.World).With(SettingKeys.AutoDetect, autoDetect)
                .With(SettingKeys.ShowActivity, details).With(SettingKeys.ShowElapsed, true);
            var snapshot = Snapshot(ProjectKind.Mixed, ActivityKind.Material);
            snapshot.Activity = new ActivitySignal(ActivityKind.Material, confidence);
            var context = PublicContext.CreateForChatbox(snapshot, settings);
            Assert.That(context.Kind, Is.EqualTo(ProjectKind.World));
            Assert.That(context.Activity, Is.EqualTo(expected));
            Assert.That(context.Activity, Is.EqualTo(PublicContext.Create(snapshot, settings).Activity));
            Assert.That(context.StartedUtc, Is.EqualTo(Started));
        }

        [TestCase(PresenceMode.Simple, true, "アバター改変中")]
        [TestCase(PresenceMode.Custom, true, "アバター改変中\nマテリアルを調整中")]
        [TestCase(PresenceMode.Custom, false, "アバター改変中")]
        public void SharesDisplayModeWithoutSendingCustomDiscordTextOrNames(PresenceMode mode, bool showActivity, string expected)
        {
            var settings = ShareNamesOnDiscord().With(SettingKeys.Mode, mode).With(SettingKeys.ShowCustomText, true)
                .With(SettingKeys.CustomDetails, "SecretDetails {project}").With(SettingKeys.CustomState, "SecretState {avatar}")
                .With(SettingKeys.ShowActivity, showActivity).With(SettingKeys.ShowElapsed, false);
            var context = PublicContext.CreateForChatbox(Snapshot(ProjectKind.Avatar, ActivityKind.Material), settings);
            Assert.That(context.StartedUtc, Is.Null);
            Assert.That(ChatboxComposer.Compose(context, ChatboxPreset.Compact, Localizer.Load("ja"), Now), Is.EqualTo(expected));
        }

        [TestCase("ja", "マテリアルを調整中")]
        [TestCase("en", "Tweaking materials")]
        public void DetailsToggleControlsDetectedMaterialWithoutHidingTimeOrRevealingNames(string language, string label)
        {
            var text = Localizer.Load(language);
            var snapshot = Snapshot(ProjectKind.Avatar, ActivityKind.Material);
            var settings = ShareNamesOnDiscord().With(SettingKeys.AutoDetect, true).With(SettingKeys.ShowElapsed, true);
            var shown = PublicContext.CreateForChatbox(snapshot, settings.With(SettingKeys.ShowActivity, true));
            var hidden = PublicContext.CreateForChatbox(snapshot, settings.With(SettingKeys.ShowActivity, false));
            Assert.That(hidden.Activity, Is.EqualTo(ActivityKind.AvatarEditing));
            foreach (ChatboxPreset preset in Enum.GetValues(typeof(ChatboxPreset)))
            {
                var elapsed = preset == ChatboxPreset.Cute ? "1h 23m" : preset == ChatboxPreset.Elegant ? "01h 23m 45s" : "01:23:45";
                Assert.That(ChatboxComposer.Compose(shown, preset, text, Now), Does.Contain(label));
                var message = ChatboxComposer.Compose(hidden, preset, text, Now);
                Assert.That(message, Does.Not.Contain(label).And.Contain(elapsed));
                Assert.That(message, Does.Not.Contain("Secret").And.Not.Contain("Android"));
            }
        }

        [TestCase(ChatboxPreset.Modern, "────  UNITY  ────\nワールド制作中")]
        [TestCase(ChatboxPreset.Minimal, "ワールド制作中\nUnity")]
        [TestCase(ChatboxPreset.Elegant, "────  +  ────\nワールド制作中\n────  +  ────")]
        [TestCase(ChatboxPreset.Cute, "꒰ঌ  制作中  ໒꒱\n♡  ワールド")]
        [TestCase(ChatboxPreset.Compact, "ワールド制作中")]
        [TestCase(ChatboxPreset.Cyber, "[ UNITY : 作業中 ]\nワールド  /  制作中")]
        public void OmitsRepeatedActivityAndHiddenTimeWithTheirSeparators(ChatboxPreset preset, string expected)
        {
            var context = Context(ProjectKind.World, ActivityKind.WorldEditing, false);
            Assert.That(ChatboxComposer.Compose(context, preset, Localizer.Load("ja"), Now), Is.EqualTo(expected));
        }

        [TestCase(-1, "00:00:00")]
        [TestCase(999, "00:00:00")]
        [TestCase(1000, "00:00:01")]
        [TestCase(90_123_456, "25:02:03")]
        [TestCase(360_000_000, "100:00:00")]
        public void CountsFullSecondsSinceUnityOpenedWithoutWrappingAtMidnight(int elapsedMs, string time)
        {
            var context = Context(ProjectKind.World, ActivityKind.Lighting);
            var message = ChatboxComposer.Compose(context, ChatboxPreset.Compact, Localizer.Load("en"), Started + elapsedMs);
            Assert.That(message, Is.EqualTo($"World Building | {time}\nAdjusting lighting"));
        }

        [TestCase("ja")]
        [TestCase("en")]
        public void EveryCombinationFitsTheChatboxAndOmitsDiscordFields(string language)
        {
            var text = Localizer.Load(language);
            foreach (ProjectKind kind in Enum.GetValues(typeof(ProjectKind)))
            foreach (ActivityKind activity in Enum.GetValues(typeof(ActivityKind)))
            {
                // Discord 向けの公開情報を渡しても、テンプレートから固有名が漏れないことを別途確認する。
                var context = PublicContext.Create(Snapshot(kind, activity), ShareNamesOnDiscord());
                foreach (ChatboxPreset preset in Enum.GetValues(typeof(ChatboxPreset)))
                {
                    var message = ChatboxComposer.Compose(context, preset, text, long.MaxValue);
                    // Cute だけは見出しと経過時間に使う 7 文字を追加で許可する。
                    var decorations = preset == ChatboxPreset.Cute ? "꒰ঌ໒꒱♡୨୧" : "";
                    Assert.That(message, Does.Match($@"^[\n\x20-\x7E─\u3040-\u30FF\u4E00-\u9FFF{decorations}]+$"));
                    if (language == "ja")
                        Assert.That(message.ToUpperInvariant(), Does.Not.Contain("AVATAR EDITING").And.Not.Contain("WORLD BUILDING")
                            .And.Not.Contain("ACTIVE").And.Not.Contain("CREATING").And.Not.Contain(" /  EDITING").And.Not.Contain(" /  BUILDING"));
                    Assert.That(message.Length, Is.InRange(1, 144));
                    Assert.That(message.Split('\n').Length, Is.InRange(1, 9));
                    Assert.That(message, Does.Not.Contain("\r").And.Not.Contain("\n\n"));
                    Assert.That(message, Does.Not.Contain("Secret").And.Not.Contain("Android"));
                    Assert.That(message, Does.Not.Contain("activity.").And.Not.Contain("chatbox.").And.Not.Contain("kind."));
                    if (ActivityKinds.IsDetailedEditing(activity))
                        Assert.That(message, Does.Contain(text.Get("activity." + activity)));
                }
            }
        }
    }
}
