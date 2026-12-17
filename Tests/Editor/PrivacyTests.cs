using System;
using System.IO;
using System.Linq;
using System.Text;
using Natu.Presence.Detection;
using Natu.Presence.Discord;
using Natu.Presence.Localization;
using Natu.Presence.Privacy;
using Natu.Presence.Settings;
using NUnit.Framework;

namespace Natu.Presence.Tests
{
    internal sealed class PrivacyTests
    {
        private static readonly string[] Secrets = { "SecretProject", "SecretAvatar", "SecretWorld", "SecretScene", "SecretObject", "2022.3.22f1", "3.10.7" };

        private static EditorSnapshot Snapshot(ProjectKind kind = ProjectKind.Mixed) => new EditorSnapshot
        {
            Activity = new ActivitySignal(ActivityKind.Material, Confidence.Certain), Kind = kind, Platform = PlatformKind.Android,
            ProjectName = Secrets[0], AvatarName = Secrets[1], WorldName = Secrets[2], SceneName = Secrets[3], ObjectName = Secrets[4],
            UnityVersion = Secrets[5], SdkVersion = Secrets[6], SessionStartedUtc = 1234,
        };

        [Test]
        public void EveryPictureNameHasAFileToRegister()
        {
            var folder = Path.GetFullPath(Product.PackageRoot + "/docs/discord-assets~");
            foreach (IconStyle style in Enum.GetValues(typeof(IconStyle)))
            foreach (ActivityKind kind in Enum.GetValues(typeof(ActivityKind)))
            {
                var snapshot = Snapshot();
                snapshot.Activity = new ActivitySignal(kind, Confidence.Certain);
                var activity = Compose(new FakeSettings().With(SettingKeys.Icons, style), snapshot);
                Assert.That(Path.Combine(folder, activity.LargeImage + ".png"), Does.Exist);
                if (activity.SmallImage != null) Assert.That(Path.Combine(folder, activity.SmallImage + ".png"), Does.Exist);
            }
        }

        private static PresenceActivity Compose(FakeSettings settings, EditorSnapshot? snapshot = null) =>
            PresenceComposer.Compose(snapshot ?? Snapshot(), settings, Localizer.Load("en"));

        private static FakeSettings ShowEverything(FakeSettings settings) => settings
            .With(SettingKeys.ShowProjectName, true).With(SettingKeys.ShowAvatarName, true).With(SettingKeys.ShowWorldName, true)
            .With(SettingKeys.ShowSceneName, true).With(SettingKeys.ShowObjectName, true).With(SettingKeys.ShowUnityVersion, true)
            .With(SettingKeys.ShowSdkVersion, true).With(SettingKeys.ShowCustomText, true).With(SettingKeys.ShowLinks, true);

        [TestCase(PlatformKind.Windows, "Unity (Windows)")]
        [TestCase(PlatformKind.MacOS, "Unity (Mac)")]
        [TestCase(PlatformKind.Android, "Unity (Android / Quest)")]
        [TestCase(PlatformKind.IOS, "Unity (iOS)")]
        [TestCase(PlatformKind.Linux, "Unity (Linux)")]
        [TestCase(PlatformKind.WebGL, "Unity (WebGL)")]
        [TestCase(PlatformKind.Unknown, "Unity")]
        [TestCase(PlatformKind.Other, "Unity")]
        public void ShowsTargetInUnityTitleOnly(PlatformKind target, string expected)
        {
            var snapshot = Snapshot();
            snapshot.Platform = target;
            var activity = Compose(new FakeSettings(), snapshot);
            Assert.That(activity.ToPayload()["name"], Is.EqualTo(expected));
            Assert.That(activity.LargeText, Is.EqualTo(expected));
            Assert.That(activity.State, Is.EqualTo("Project : SecretProject"));
        }

        [Test]
        public void RespectsTargetPrivacyAndCustomApplications()
        {
            var hidden = Compose(new FakeSettings().With(SettingKeys.ShowPlatform, false));
            Assert.That(hidden.ApplicationName, Is.EqualTo("Unity"));
            Assert.That(hidden.Signature, Does.Not.Contain("Android"));
            var generic = Compose(new FakeSettings().With(SettingKeys.Privacy, PrivacyMode.GenericOnly));
            Assert.That(generic.ToPayload()["name"], Is.EqualTo("Unity"));
            var custom = Compose(new FakeSettings().With(SettingKeys.ApplicationId, DiscordTests.TestApplicationId));
            Assert.That(custom.ToPayload().ContainsKey("name"), Is.False);
            Assert.That(custom.State, Is.EqualTo("Project : SecretProject · Android / Quest"));
        }

        [Test]
        public void HidesOtherNamesAndVersionsByDefault()
        {
            var activity = Compose(new FakeSettings());
            foreach (var secret in Secrets.Skip(1)) Assert.That(activity.Signature, Does.Not.Contain(secret));
            Assert.That(activity.Details, Is.EqualTo("Tweaking materials"));
            Assert.That(activity.State, Is.EqualTo("Project : SecretProject"));
            Assert.That(Compose(new FakeSettings().With(SettingKeys.ShowProjectName, false)).ToPayload().ContainsKey("state"), Is.False);
            Assert.That(activity.StartedUtcMs, Is.EqualTo(1234));
        }

        [Test]
        public void ShowsOnlySelectedInformation()
        {
            var activity = Compose(new FakeSettings().With(SettingKeys.ShowProjectName, true).With(SettingKeys.ShowUnityVersion, true));
            Assert.That(activity.State, Is.EqualTo("Project : SecretProject"));
            Assert.That(activity.LargeText, Is.EqualTo("Unity 2022.3.22f1"));
            foreach (var secret in new[] { Secrets[1], Secrets[2], Secrets[3], Secrets[4], Secrets[6] })
                Assert.That(activity.Signature, Does.Not.Contain(secret));
        }

        [Test]
        public void LocalizesProjectLabelAndKeepsOtherFieldsOptional()
        {
            var settings = new FakeSettings().With(SettingKeys.ShowProjectName, true);
            var snapshot = Snapshot();
            snapshot.ProjectName = "  アバター改変  ";
            var activity = PresenceComposer.Compose(snapshot, settings, Localizer.Load("ja"));
            Assert.That(activity.State, Is.EqualTo("プロジェクト : アバター改変"));
            Assert.That(Compose(settings, snapshot).State, Is.EqualTo("Project : アバター改変"));
            Assert.That(Compose(settings.With(SettingKeys.ShowProjectName, false), snapshot).State, Is.Null);
        }

        [Test]
        public void DoesNotAddProjectLabelToEmptyNamesOrCustomTemplates()
        {
            var settings = new FakeSettings().With(SettingKeys.ShowProjectName, true);
            var snapshot = Snapshot();
            snapshot.ProjectName = "  ";
            Assert.That(Compose(settings, snapshot).State, Is.Null);
            settings.With(SettingKeys.Mode, PresenceMode.Custom).With(SettingKeys.ShowCustomText, true)
                .With(SettingKeys.CustomState, "Making {project}");
            Assert.That(Compose(settings).State, Is.EqualTo("Making SecretProject"));
        }

        [Test]
        public void TemplatesCannotRevealHiddenInformation()
        {
            const string all = "{activity} {project} {avatar} {world} {scene} {object} {platform} {unity} {sdk} {unknown}";
            var activity = Compose(new FakeSettings()
                .With(SettingKeys.ShowProjectName, false)
                .With(SettingKeys.Mode, PresenceMode.Custom).With(SettingKeys.ShowCustomText, true)
                .With(SettingKeys.CustomDetails, all).With(SettingKeys.CustomState, all));
            foreach (var secret in Secrets) Assert.That(activity.Signature, Does.Not.Contain(secret));
            Assert.That(activity.Details, Does.Contain("Tweaking materials").And.Contain("{unknown}"));
        }

        [Test]
        public void RemovesSeparatorsLeftByHiddenInformation()
        {
            var settings = new FakeSettings().With(SettingKeys.Mode, PresenceMode.Custom).With(SettingKeys.ShowCustomText, true)
                .With(SettingKeys.ShowProjectName, false).With(SettingKeys.ShowSceneName, true)
                .With(SettingKeys.CustomDetails, "{project} | {scene} | {avatar}");
            Assert.That(Compose(settings).Details, Is.EqualTo("SecretScene"));
        }

        [Test]
        public void GenericModeOverridesEverySwitch()
        {
            var settings = ShowEverything(new FakeSettings()).With(SettingKeys.Privacy, PrivacyMode.GenericOnly)
                .With(SettingKeys.Mode, PresenceMode.Custom).With(SettingKeys.CustomDetails, "{project}my text")
                .With(SettingKeys.LinkLabel1, "label").With(SettingKeys.LinkUrl1, "https://example.com/");
            var activity = Compose(settings);
            foreach (var secret in Secrets.Concat(new[] { "my text", "example.com" })) Assert.That(activity.Signature, Does.Not.Contain(secret));
            Assert.That(activity.Details, Is.EqualTo("Creating in Unity"));
            Assert.That(activity.State, Is.Null);
            Assert.That(activity.StartedUtcMs, Is.Null);
        }

        [Test]
        public void StoppedModeSendsNothing() =>
            Assert.That(Compose(ShowEverything(new FakeSettings()).With(SettingKeys.Privacy, PrivacyMode.Stopped)), Is.Null);

        [Test]
        public void SimpleModeShowsOnlyGeneralActivity()
        {
            var activity = Compose(ShowEverything(new FakeSettings()).With(SettingKeys.Mode, PresenceMode.Simple), Snapshot(ProjectKind.Avatar));
            Assert.That(activity.Details, Is.EqualTo("Customizing an avatar"));
            foreach (var secret in Secrets) Assert.That(activity.Signature, Does.Not.Contain(secret));
        }

        [TestCase(ProjectKind.Avatar, "アバターを改変中")]
        [TestCase(ProjectKind.World, "ワールドを制作中")]
        public void UsesJapaneseWorkTypeForStatusAndIconWhenAutoDetectionIsOff(ProjectKind kind, string expected)
        {
            var settings = new FakeSettings().With(SettingKeys.AutoDetect, false);
            var activity = PresenceComposer.Compose(Snapshot(kind), settings, Localizer.Load("ja"));
            Assert.That(activity.Details, Is.EqualTo(expected));
            Assert.That(activity.SmallText, Is.EqualTo(expected));
        }

        [TestCase(ActivityKind.PoiyomiMaterial, "Poiyomi を調整中")]
        [TestCase(ActivityKind.LilToonMaterial, "lilToon を調整中")]
        [TestCase(ActivityKind.MaterialSwitch, "マテリアルの切り替えを設定中")]
        [TestCase(ActivityKind.MenuSetup, "メニューを設定中")]
        public void ShowsExternalToolDetailsOnlyWhenEnabled(ActivityKind kind, string expected)
        {
            var snapshot = Snapshot(ProjectKind.Avatar);
            snapshot.Activity = new ActivitySignal(kind, Confidence.Certain);
            var settings = new FakeSettings().With(SettingKeys.ShowProjectName, false);
            var text = Localizer.Load("ja");
            var activity = PresenceComposer.Compose(snapshot, settings, text);
            Assert.That(activity.Details, Is.EqualTo(expected));
            Assert.That(activity.SmallText, Is.EqualTo(expected));
            Assert.That(activity.SmallImage, Is.EqualTo("simple_edit"));
            foreach (var secret in Secrets) Assert.That(activity.Signature, Does.Not.Contain(secret));
            settings.With(SettingKeys.ShowActivity, false);
            var hidden = PresenceComposer.Compose(snapshot, settings, text);
            Assert.That(hidden.Details, Is.EqualTo("アバターを改変中"));
            Assert.That(hidden.Signature, Does.Not.Contain(expected));
        }

        [Test]
        public void FallsBackWhenDetectionIsUncertain()
        {
            var snapshot = Snapshot(ProjectKind.World);
            snapshot.Activity = new ActivitySignal(ActivityKind.Udon, Confidence.Low);
            Assert.That(Compose(new FakeSettings(), snapshot).Details, Is.EqualTo("Building a world"));
        }

        [TestCase(@"editing C:\Users\me\Project", "Users")]
        [TestCase(@"\\server\share\file", "server")]
        [TestCase("see /Users/me/Project", "me/")]
        [TestCase("/home/me/x", "home")]
        [TestCase("id avtr_01234567-89ab-cdef-0123-456789abcdef", "0123")]
        [TestCase("WRLD_01234567-89AB-CDEF-0123-456789ABCDEF", "0123")]
        public void MasksPathsAndContentIds(string text, string secret) => Assert.That(TextGuard.Clean(text), Does.Not.Contain(secret));

        [TestCase("Android / Quest")]
        [TestCase("16:9 and 1/2")]
        [TestCase("日本語のアバター名")]
        public void KeepsOrdinaryText(string text) => Assert.That(TextGuard.Clean(text), Is.EqualTo(text));

        [Test]
        public void LimitsLengthWithoutBreakingCharacters()
        {
            var text = TextGuard.Clean(string.Concat(Enumerable.Repeat("あ\U0001F600", 100)));
            Assert.That(Encoding.UTF8.GetByteCount(text), Is.LessThanOrEqualTo(TextGuard.MaxTextBytes));
            Assert.That(text.IndexOf('\ufffd'), Is.Negative);
            Assert.That(text, Does.EndWith("…"));
            Assert.That(new UTF8Encoding(false, true).GetBytes(text), Is.Not.Empty);
            Assert.That(TextGuard.Clean("a").Length, Is.GreaterThanOrEqualTo(2));
            Assert.That(TextGuard.Clean(" \n "), Is.Null);
        }

        [TestCase("https://example.com/page?x=1", true)]
        [TestCase("https://例え.jp/", true)]
        [TestCase("http://example.com/", false)]
        [TestCase("javascript:alert(1)", false)]
        [TestCase("file:///C:/secret", false)]
        [TestCase("https://user:pass@example.com/", false)]
        [TestCase("https://localhost/", false)]
        [TestCase("https://192.168.0.1/", false)]
        [TestCase("https://[::1]/", false)]
        [TestCase("https://example.com:8443/", false)]
        [TestCase("https://nas.local/", false)]
        [TestCase("example.com", false)]
        [TestCase("", false)]
        public void ValidatesLinks(string url, bool expected) => Assert.That(TextGuard.TryGetLink(url, out _), Is.EqualTo(expected));

        [Test]
        public void SendsValidLinksOnly()
        {
            var settings = new FakeSettings().With(SettingKeys.ShowLinks, true)
                .With(SettingKeys.LinkLabel1, "Shop").With(SettingKeys.LinkUrl1, "https://example.com/")
                .With(SettingKeys.LinkLabel2, "Bad").With(SettingKeys.LinkUrl2, "http://example.com/");
            Assert.That(Compose(settings).Buttons.Select(b => b.Key), Is.EqualTo(new[] { "Shop" }));
        }

        [Test]
        public void LogsHideHomeFolder()
        {
            var home = System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile);
            Assert.That(PresenceLog.Redact(Path.Combine(home, "x")), Does.Not.Contain(home));
        }
    }

    internal sealed class SettingsTests : TemporaryDataTest
    {
        [Test]
        public void StartsWithoutConsent()
        {
            var store = new SettingsStore(Data);
            Assert.That(store.HasDecidedConsent || store.MayShare || store.MayTrack, Is.False);
            Assert.That(File.Exists(Data.SettingsFile), Is.False);
        }

        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(false, false)]
        public void StoresConsentSeparately(bool share, bool track)
        {
            new SettingsStore(Data).SaveConsent(share, track);
            var store = new SettingsStore(Data);
            Assert.That((store.HasDecidedConsent, store.MayShare, store.MayTrack), Is.EqualTo((true, share, track)));
        }

        [Test]
        public void FreshDefaultsSurviveReloadAndExplicitOptOut()
        {
            var store = new SettingsStore(Data);
            store.SaveConsent(true, false);
            store = new SettingsStore(Data);
            Assert.That(store.Get(SettingKeys.ShowProjectName) && store.Get(SettingKeys.ShowPlatform), Is.True);
            Assert.That(store.Get(SettingKeys.ShowSceneName), Is.False);
            store.SetGlobal(SettingKeys.ShowPlatform, false);
            store.SaveConsent(true, false, false);
            store.SaveConsent(true, true);
            Assert.That(store.Get(SettingKeys.ShowProjectName) || store.Get(SettingKeys.ShowPlatform), Is.False);
        }

        [Test]
        public void OldConsentDoesNotExposePreviouslyHiddenFields()
        {
            Directory.CreateDirectory(Data.Root);
            File.WriteAllText(Data.SettingsFile, "{\"values\":{\"consent.version\":1,\"consent.presence\":true}}");
            var store = new SettingsStore(Data);
            Assert.That(store.MayShare, Is.True);
            store.SaveConsent(true, true);
            Assert.That(store.Get(SettingKeys.ShowProjectName) || store.Get(SettingKeys.ShowPlatform), Is.False);
        }

        [Test]
        public void ProjectOverridesDoNotAffectOtherProjects()
        {
            var store = new SettingsStore(Data);
            store.SaveConsent(true, true);
            store.OpenProject(NewId());
            store.SetProject(SettingKeys.Privacy, PrivacyMode.Stopped);
            store.SetProject(SettingKeys.TrackingEnabled, false);
            Assert.That((store.Get(SettingKeys.Privacy), store.MayTrack), Is.EqualTo((PrivacyMode.Stopped, false)));
            store.OpenProject(NewId());
            Assert.That((store.Get(SettingKeys.Privacy), store.MayTrack), Is.EqualTo((PrivacyMode.Normal, true)));
        }

        [Test]
        public void PrivacyDoesNotStopTracking()
        {
            var store = new SettingsStore(Data);
            store.SaveConsent(true, true);
            store.SetGlobal(SettingKeys.Privacy, PrivacyMode.Stopped);
            Assert.That(store.MayTrack, Is.True);
            store.SetGlobal(SettingKeys.TrackingEnabled, false);
            Assert.That(store.MayShare, Is.True);
        }

        [Test]
        public void ReturnsToNoConsentWhenFileIsBroken()
        {
            new SettingsStore(Data).SaveConsent(true, true);
            File.WriteAllText(Data.SettingsFile, "{ broken");
            var store = new SettingsStore(Data);
            Assert.That(store.HasDecidedConsent, Is.False);
            Assert.That(File.Exists(Data.SettingsFile + ".invalid"), Is.True);
        }

        [Test]
        public void StopsSharingWhenProjectSettingsAreBroken()
        {
            var id = NewId();
            var store = new SettingsStore(Data);
            store.SaveConsent(true, true);
            store.OpenProject(id);
            store.SetProject(SettingKeys.Privacy, PrivacyMode.Stopped);
            File.WriteAllText(Data.ProjectSettingsFile(id), "{ broken");
            store.OpenProject(id);
            Assert.That(store.Get(SettingKeys.Privacy), Is.EqualTo(PrivacyMode.Stopped));
            store.SetProject(SettingKeys.Privacy, PrivacyMode.Normal);
            Assert.That(store.Get(SettingKeys.Privacy), Is.EqualTo(PrivacyMode.Normal));
        }

        [Test]
        public void MergesChangesFromAnotherEditor()
        {
            var a = new SettingsStore(Data);
            var b = new SettingsStore(Data);
            a.SetGlobal(SettingKeys.ShowSceneName, true);
            b.SetGlobal(SettingKeys.ShowProjectName, false);
            Assert.That(b.GetGlobal(SettingKeys.ShowSceneName), Is.True);
            var changed = 0;
            a.Changed += () => changed++;
            a.PollExternalChanges();
            Assert.That((a.GetGlobal(SettingKeys.ShowProjectName), changed), Is.EqualTo((false, 1)));
        }

        [Test]
        public void IgnoresInvalidValues()
        {
            Directory.CreateDirectory(Data.Root);
            File.WriteAllText(Data.SettingsFile,
                "{\"values\":{\"tracking.idleMinutes\":7,\"presence.privacy\":\"Everything\",\"show.sceneName\":\"yes\",\"future\":1}}");
            var store = new SettingsStore(Data);
            Assert.That(store.GetGlobal(SettingKeys.IdleMinutes), Is.EqualTo(5));
            Assert.That(store.GetGlobal(SettingKeys.Privacy), Is.EqualTo(PrivacyMode.Normal));
            Assert.That(store.GetGlobal(SettingKeys.ShowSceneName), Is.False);
            store.SetGlobal(SettingKeys.ShowSceneName, true);
            Assert.That(File.ReadAllText(Data.SettingsFile), Does.Contain("future"), "知らない項目を消さない");
        }
    }
}
