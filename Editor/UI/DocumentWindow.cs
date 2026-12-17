using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;

namespace Natu.Presence.UI
{
    /// <summary>パッケージに含まれる Markdown の文書を表示する。対応するアプリがない環境や、オフラインでも読める。</summary>
    internal sealed class DocumentWindow : EditorWindow
    {
        private static readonly Regex Link = new Regex(@"\[([^\]]+)\]\(([^)]+)\)", RegexOptions.CultureInvariant);

        [SerializeField] private string _file;
        private WindowFont _font;

        public static void Open(string file)
        {
            var window = GetWindow<DocumentWindow>(true);
            window._file = file;
            window.titleContent = new GUIContent(Product.Name);
            window.minSize = new Vector2(360, 320);
            window.Build();
        }

        private void CreateGUI()
        {
            if (_file != null) Build();
        }

        private void OnDisable()
        {
            _font?.Dispose();
            _font = null;
        }

        private void Build()
        {
            var root = rootVisualElement;
            root.Clear();
            Ui.ApplyStyle(root);
            (_font = _font ?? new WindowFont()).Apply(root);
            var page = new ScrollView(ScrollViewMode.Vertical).Class("np-page").AddTo(root);
            var folder = PackageInfo.FindForAssembly(typeof(DocumentWindow).Assembly)?.resolvedPath;
            var path = folder == null ? null : Path.Combine(folder, _file);
            if (path != null && File.Exists(path)) Render(File.ReadAllText(path, Encoding.UTF8), page);
        }

        /// <summary>同梱の文書で使う見出し・段落・箇条書き・コードだけを扱う。</summary>
        internal static void Render(string markdown, VisualElement parent)
        {
            var paragraph = new StringBuilder();
            void Flush()
            {
                if (paragraph.Length == 0) return;
                Add(paragraph.ToString(), "np-paragraph", "np-document-text");
                paragraph.Clear();
            }
            void Add(string text, params string[] classes)
            {
                var label = Ui.Text(Plain(text), classes).AddTo(parent);
                label.selection.isSelectable = true;
            }

            var code = false;
            foreach (var raw in markdown.Replace("\r", "").Split('\n'))
            {
                var line = raw.TrimEnd();
                // Web 版のスクリーンショットは取得しない。操作手順は本文だけで読める。
                if (!code && line.StartsWith("![")) Flush();
                else if (line.StartsWith("```"))
                {
                    Flush();
                    code = !code;
                }
                else if (code) Add(raw, "np-paragraph", "np-document-item");
                else if (line.Length == 0) Flush();
                else if (line.StartsWith("# "))
                {
                    Flush();
                    Add(line.Substring(2), "np-title");
                }
                else if (line.StartsWith("#"))
                {
                    Flush();
                    Add(line.TrimStart('#', ' '), "np-subheading");
                }
                else if (Regex.IsMatch(line, @"^\s*(-|\d+\.) "))
                {
                    Flush();
                    Add(Regex.Replace(line, @"^\s*- ", "• "), "np-paragraph", "np-document-item");
                }
                else paragraph.Append(paragraph.Length == 0 ? "" : " ").Append(line);
            }
            Flush();
        }

        /// <summary>装飾の記号を取り除く。外部のリンクは、行き先が分かるように URL を添える。</summary>
        internal static string Plain(string text) => Link.Replace(text, match =>
        {
            var url = match.Groups[2].Value;
            var label = match.Groups[1].Value;
            return url.StartsWith("https://") && url != label ? $"{label} ({url})" : label;
        }).Replace("**", "").Replace("`", "");
    }
}
