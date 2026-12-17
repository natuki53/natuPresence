using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Natu.Presence.Settings;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;
using UnityEngine;

namespace Natu.Presence.Localization
{
    /// <summary>言語ごとの JSON から文字列を取り出す。</summary>
    internal sealed class Localizer
    {
        public static readonly string[] Languages = { "ja", "en" };

        private static readonly Dictionary<string, Localizer> Cache = new Dictionary<string, Localizer>();
        private readonly Dictionary<string, object> _texts;

        private Localizer(string language, Dictionary<string, object> texts)
        {
            Language = language;
            _texts = texts;
            Culture = CultureInfo.GetCultureInfo(language == "ja" ? "ja-JP" : "en-US");
        }

        public string Language { get; }
        public CultureInfo Culture { get; }
        public IEnumerable<string> Keys => _texts.Keys;

        public static Localizer For(DisplayLanguage language) => Load(Resolve(language, Application.systemLanguage));

        internal static string Resolve(DisplayLanguage language, SystemLanguage system)
        {
            if (language == DisplayLanguage.Auto) return system == SystemLanguage.Japanese ? "ja" : "en";
            return language == DisplayLanguage.Japanese ? "ja" : "en";
        }

        internal static Localizer Load(string language)
        {
            if (Cache.TryGetValue(language, out var localizer)) return localizer;
            Dictionary<string, object> texts;
            try
            {
                var root = PackageInfo.FindForAssembly(typeof(Localizer).Assembly)?.resolvedPath ?? Path.GetFullPath(Product.PackageRoot);
                texts = Json.ParseObject(File.ReadAllText(Path.Combine(root, "Editor", "Localization", language + ".json")));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is JsonFormatException)
            {
                PresenceLog.Warn("localization:" + language, "翻訳ファイルを読み取れませんでした。", e);
                return new Localizer(language, new Dictionary<string, object>());
            }
            return Cache[language] = new Localizer(language, texts);
        }

        public bool Has(string key) => _texts.ContainsKey(key);

        /// <summary>見つからない場合はキーを返し、抜けに気づけるようにする。</summary>
        public string Get(string key) => _texts.TryGetValue(key, out var value) && value is string text ? text : key;

        public string Format(string key, params object[] args) => string.Format(Culture, Get(key), args);

        public string Duration(long ms)
        {
            var minutes = ms / 60_000;
            return minutes < 60 ? Format("time.minutes", minutes) : Format("time.hours", minutes / 60, minutes % 60);
        }
    }
}
