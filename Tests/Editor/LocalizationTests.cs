using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Natu.Presence.Chatbox;
using Natu.Presence.Discord;
using Natu.Presence.Integrations;
using Natu.Presence.Localization;
using Natu.Presence.Settings;
using NUnit.Framework;
using UnityEditor.Compilation;
using UnityEngine;

namespace Natu.Presence.Tests
{
    internal sealed class LocalizationTests
    {
        [Test]
        public void LanguagesHaveSameKeysAndPlaceholders()
        {
            var ja = Localizer.Load("ja");
            var en = Localizer.Load("en");
            Assert.That(ja.Keys, Is.EquivalentTo(en.Keys));
            Assert.That(ja.Keys.Count(), Is.GreaterThan(100));
            foreach (var key in ja.Keys)
            {
                Assert.That(Placeholders(ja.Get(key)), Is.EqualTo(Placeholders(en.Get(key))), key);
                Assert.That(string.IsNullOrWhiteSpace(ja.Get(key)) || string.IsNullOrWhiteSpace(en.Get(key)), Is.False, key);
            }
        }

        private static string Placeholders(string text) =>
            string.Join(",", Regex.Matches(text, @"\{\w+\}").Cast<Match>().Select(m => m.Value).Distinct().OrderBy(v => v));

        [Test]
        public void EveryUsedKeyExists()
        {
            var text = Localizer.Load("en");
            var root = Path.Combine(Path.GetFullPath(Product.PackageRoot), "Editor");
            var settings = typeof(SettingKeys).GetFields().Select(f => (f.GetValue(null) as SettingKey)?.Name).ToList();
            foreach (var file in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                foreach (Match match in Regex.Matches(File.ReadAllText(file),
                             @"(?:Get|Format|Tile|Choice|Toggle|TextField|FeatureToggle|AddPage|AddColumn)\((?:[^""()]*, )?""([a-z]+\.[A-Za-z0-9.]+)"""))
                {
                    var key = match.Groups[1].Value;
                    if (!settings.Contains(key) && !key.EndsWith(".")) Assert.That(text.Has(key), key + " in " + Path.GetFileName(file));
                }
            }
            void All<T>(string prefix) where T : Enum
            {
                foreach (T value in Enum.GetValues(typeof(T))) Assert.That(text.Has(prefix + value), prefix + value);
            }
            All<ActivityKind>("activity.");
            All<ProjectKind>("kind.");
            All<RpcStatus>("discord.");
            All<ToolSupport>("tool.");
            All<PresenceMode>("setting.mode.");
            All<IconStyle>("setting.iconStyle.");
            All<ChatboxPreset>("chatbox.preset.");
            All<ChatboxStatus>("chatbox.status.");
            All<PrivacyMode>("setting.privacy.");
            All<WorkMode>("setting.workMode.");
            All<DisplayLanguage>("setting.language.");
            All<DisplayLanguage>("setting.uiLanguage.");
            foreach (PlatformKind value in Enum.GetValues(typeof(PlatformKind)))
                if (value != PlatformKind.Unknown) Assert.That(text.Has("platform." + value), value.ToString());
            foreach (var minutes in SettingKeys.IdleMinuteChoices) Assert.That(text.Has("setting.idle." + minutes));
        }

        [Test]
        public void ChoosesLanguage()
        {
            Assert.That(Localizer.Resolve(DisplayLanguage.Auto, SystemLanguage.Japanese), Is.EqualTo("ja"));
            Assert.That(Localizer.Resolve(DisplayLanguage.Auto, SystemLanguage.French), Is.EqualTo("en"));
            Assert.That(Localizer.Resolve(DisplayLanguage.Japanese, SystemLanguage.English), Is.EqualTo("ja"));
            Assert.That(Localizer.Resolve(DisplayLanguage.English, SystemLanguage.Japanese), Is.EqualTo("en"));
            Assert.That(Localizer.Load("ja").Duration(3_900_000), Is.EqualTo("1 時間 5 分"));
        }

        [Test]
        public void NothingIsIncludedInPlayerBuilds()
        {
            var player = CompilationPipeline.GetAssemblies(AssembliesType.Player).Select(a => a.name);
            Assert.That(player.Where(n => n.StartsWith("natuPresence", StringComparison.OrdinalIgnoreCase)), Is.Empty);
        }
    }
}
