using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Natu.Presence.UI
{
    /// <summary>
    /// 英数字は Unity 標準のフォントのまま、日本語の文字を 1 つのフォントにそろえる。
    /// Unity の標準では、代わりのフォントで表示した文字が太字かどうかを区別せずに使い回されるため、
    /// 先に太字で使われた漢字だけが普通の文章でも太くなる。日本語は 1 つの字形だけを使い、太字はそこから作らせて防ぐ。
    /// </summary>
    internal sealed class WindowFont : IDisposable
    {
        private const int BoldIndex = 7;

#if UNITY_EDITOR_WIN
        private static readonly string[] Families = { "Yu Gothic UI", "Meiryo UI" };
#elif UNITY_EDITOR_OSX
        private static readonly string[] Families = { "Hiragino Sans", "Hiragino Kaku Gothic ProN" };
#else
        private static readonly string[] Families = { "Noto Sans CJK JP", "Noto Sans JP" };
#endif

        private readonly List<FontAsset> _assets = new List<FontAsset>();
        private bool _cuteSymbols;
        private VisualElement _root;
        private IVisualElementScheduledItem _watch;

        /// <summary>必要なフォントがない環境では何もせず、Unity の標準の表示に任せる。</summary>
        public void Apply(VisualElement root)
        {
            if (_assets.Count == 0 && !Create()) return;
            root.style.unityFontDefinition = FontDefinition.FromSDFFont(_assets[0]);
            if (_root == root) return;
            _watch?.Pause();
            _root = root;
            _watch = root.schedule.Execute(Maintain).Every(1000);
        }

        /// <summary>
        /// シーンを開くと、保護していないテクスチャとマテリアルは破棄され、文字がすべて消える。
        /// 文字の種類が増えるとテクスチャが追加されるため、定期的に保護する。間に合わずに破棄されたときは作り直す。
        /// </summary>
        internal void Maintain()
        {
            if (_assets.Count == 0) return;
            foreach (var asset in _assets)
            {
                if (Protect(asset)) continue;
                Release();
                if (Create()) _root.style.unityFontDefinition = FontDefinition.FromSDFFont(_assets[0]);
                else _root.style.unityFontDefinition = StyleKeyword.Null;
                return;
            }
        }

        private static bool Protect(FontAsset asset)
        {
            if (asset == null || asset.material == null) return false;
            asset.hideFlags = HideFlags.HideAndDontSave;
            asset.material.hideFlags = HideFlags.HideAndDontSave;
            // 配列には次のアトラス用の空き枠もある。使用中のテクスチャだけを保護する。
            var textures = asset.atlasTextures;
            for (var i = 0; i < asset.atlasTextureCount; i++)
            {
                var texture = textures[i];
                if (texture == null) return false;
                texture.hideFlags = HideFlags.HideAndDontSave;
            }
            return true;
        }

        private bool Create()
        {
            var regular = Keep(FromEditor("Fonts/Inter/Inter-Regular.ttf"));
            var bold = Keep(FromEditor("Fonts/Inter/Inter-SemiBold.ttf"));
#if UNITY_EDITOR_OSX
            var japanese = Keep(FromSystem("W3", "Regular"));
#else
            var japanese = Keep(FromSystem("Regular", "W3"));
#endif
            if (regular == null || bold == null || japanese == null)
            {
                Release();
                return false;
            }
            regular.fallbackFontAssetTable = new List<FontAsset> { japanese };
            regular.fontWeightTable[BoldIndex].regularTypeface = bold;
            if (_cuteSymbols) AddCuteFonts(regular);
            return true;
        }

        /// <summary>Cute を表示するときにだけ、Unity の標準フォントにない飾り文字を補う。</summary>
        public void EnableCuteSymbols()
        {
            if (_cuteSymbols) return;
            _cuteSymbols = true;
            if (_assets.Count > 0) AddCuteFonts(_assets[0]);
        }

        private void AddCuteFonts(FontAsset regular)
        {
#if UNITY_EDITOR_WIN
            var families = new[] { "Microsoft Yi Baiti", "Nirmala UI", "Segoe UI" };
#elif UNITY_EDITOR_OSX
            var families = new[] { "Apple Symbols", "Noto Sans Yi", "Bangla Sangam MN", "Lao Sangam MN", "Oriya Sangam MN" };
#else
            var families = new[] { "Noto Sans Symbols 2", "Noto Sans Yi", "Noto Sans Bengali", "Noto Sans Lao", "Noto Sans Oriya" };
#endif
            var installed = new HashSet<string>(Font.GetOSInstalledFontNames());
            foreach (var family in families)
            {
                if (!installed.Contains(family)) continue;
                var symbols = Keep(FontAsset.CreateFontAsset(family, "Regular"));
                if (symbols != null) regular.fallbackFontAssetTable.Add(symbols);
            }
        }

        private static FontAsset FromEditor(string path)
        {
            var font = EditorGUIUtility.Load(path) as Font;
            return font == null ? null : FontAsset.CreateFontAsset(font);
        }

        private static FontAsset FromSystem(params string[] styles)
        {
            var installed = new HashSet<string>(Font.GetOSInstalledFontNames());
            foreach (var family in Families)
            {
                if (!installed.Contains(family)) continue;
                foreach (var style in styles)
                {
                    var asset = FontAsset.CreateFontAsset(family, style);
                    if (asset != null) return asset;
                }
            }
            return null;
        }

        private FontAsset Keep(FontAsset asset)
        {
            if (asset == null) return null;
            Protect(asset);
            _assets.Add(asset);
            return asset;
        }

        public void Dispose()
        {
            _watch?.Pause();
            _watch = null;
            _root = null;
            Release();
        }

        private void Release()
        {
            foreach (var asset in _assets)
            {
                if (asset == null) continue;
                foreach (var texture in asset.atlasTextures)
                    if (texture != null) Object.DestroyImmediate(texture);
                if (asset.material != null) Object.DestroyImmediate(asset.material);
                Object.DestroyImmediate(asset);
            }
            _assets.Clear();
        }
    }
}
