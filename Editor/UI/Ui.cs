using System;
using System.Collections.Generic;
using Natu.Presence.Localization;
using Natu.Presence.Settings;
using UnityEditor;
using UnityEngine.UIElements;

namespace Natu.Presence.UI
{
    /// <summary>画面で繰り返し使う部品。</summary>
    internal static class Ui
    {
        public static T Class<T>(this T element, params string[] names) where T : VisualElement
        {
            foreach (var name in names) element.AddToClassList(name);
            return element;
        }

        public static T AddTo<T>(this T element, VisualElement parent) where T : VisualElement
        {
            parent.Add(element);
            return element;
        }

        /// <summary>ウィンドウの最上位に、共通のスタイルと現在のテーマを適用する。</summary>
        public static void ApplyStyle(VisualElement root)
        {
            root.Class("np-root").EnableInClassList("np-dark", EditorGUIUtility.isProSkin);
            var style = AssetDatabase.LoadAssetAtPath<StyleSheet>(Product.PackageRoot + "/Editor/UI/PresenceWindow.uss");
            if (style != null && !root.styleSheets.Contains(style)) root.styleSheets.Add(style);
        }

        public static void Show(this VisualElement element, bool visible) =>
            element.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;

        public static Label Text(string text, params string[] classes) => new Label { text = text }.Literal().Class(classes);

        /// <summary>利用者が付けた名前などを、装飾のタグや "\n" として解釈せず、そのまま表示する。</summary>
        public static T Literal<T>(this T element) where T : TextElement
        {
            element.enableRichText = false;
            element.parseEscapeSequences = false;
            return element;
        }

        public static Button Button(string text, Action clicked) => new Button(clicked) { text = text };

        public static VisualElement Row(params VisualElement[] children)
        {
            var row = new VisualElement().Class("np-row");
            foreach (var child in children) row.Add(child);
            return row;
        }

        /// <summary>設定の入力欄と同じ配置で、ラベルの右に文字やボタンを並べる。</summary>
        public static VisualElement Field(string label, params VisualElement[] children)
        {
            var field = new VisualElement().Class("np-field");
            new Label(label).Class("unity-base-field__label").AddTo(field);
            var content = new VisualElement().Class("np-field-content").AddTo(field);
            for (var i = 0; i < children.Length; i++)
            {
                children[i].EnableInClassList("np-gap", i > 0);
                content.Add(children[i]);
            }
            return field;
        }

        /// <summary>見出し付きのまとまり。</summary>
        public static VisualElement Section(VisualElement parent, string title)
        {
            var section = new VisualElement().Class("np-section").AddTo(parent);
            Text(title, "np-heading").AddTo(section);
            return section;
        }
    }

    /// <summary>画面の 1 ページ。</summary>
    internal abstract class PresencePage : ScrollView
    {
        protected PresencePage(PresenceRuntime runtime, Localizer text) : base(ScrollViewMode.Vertical)
        {
            Runtime = runtime;
            L = text;
            this.Class("np-page");
        }

        protected PresenceRuntime Runtime { get; }
        protected Localizer L { get; }

        /// <summary>表示されたときと、履歴や設定が変わったときに呼ばれる。</summary>
        public virtual void Refresh() { }

        /// <summary>表示中に 1 秒ごとに呼ばれる。</summary>
        public virtual void Tick() { }
    }

    /// <summary>
    /// 設定項目の入力欄。適用先がプロジェクトのときは、項目ごとに「上書き」を選べるようにする。
    /// </summary>
    internal sealed class SettingsForm
    {
        private readonly SettingsStore _store;
        private readonly Localizer _text;
        private readonly Action<string> _onError;
        private readonly List<Action> _refreshers = new List<Action>();
        private bool _projectScope;

        public SettingsForm(SettingsStore store, Localizer text, Action<string> onError)
        {
            _store = store;
            _text = text;
            _onError = onError;
        }

        /// <summary>「すべてのプロジェクト」と「このプロジェクトだけ」を切り替える欄。</summary>
        public void ScopeSelector(VisualElement parent)
        {
            var choices = new List<string> { _text.Get("settings.scope.global"), _text.Get("settings.scope.project") };
            var field = new DropdownField(_text.Get("settings.scope"), choices, 0) { tooltip = _text.Get("settings.scope.tip") };
            field.Class("np-field").RegisterValueChangedCallback(change =>
            {
                _projectScope = choices.IndexOf(change.newValue) == 1;
                Refresh();
            });
            field.AddTo(new VisualElement().Class("np-section").AddTo(parent));
            _refreshers.Add(() =>
            {
                field.SetEnabled(_store.HasProject);
                if (!_store.HasProject) _projectScope = false;
                field.SetValueWithoutNotify(choices[_projectScope ? 1 : 0]);
            });
        }

        public Toggle Toggle(VisualElement parent, SettingKey<bool> key, string labelKey) =>
            (Toggle)Add(parent, key, new Toggle(), labelKey, v => v, v => v);

        /// <summary>「このプロジェクトだけ」を選んでいる間だけ表示する項目。</summary>
        public void ProjectToggle(VisualElement parent, SettingKey<bool> key, string labelKey)
        {
            var row = Toggle(parent, key, labelKey).parent;
            _refreshers.Add(() => row.Show(_projectScope));
        }

        public TextField TextField(VisualElement parent, SettingKey<string> key, string labelKey) =>
            (TextField)Add(parent, key, new TextField { isDelayed = true }, labelKey, v => v, v => v);

        /// <summary>選択肢の表示名は「labelKey.値」から取り出す。</summary>
        public void Choice<T>(VisualElement parent, SettingKey<T> key, string labelKey, params T[] values)
        {
            var names = new List<string>();
            foreach (var value in values) names.Add(_text.Get($"{labelKey}.{value}"));
            Add(parent, key, new DropdownField(names, 0), labelKey, value =>
            {
                var index = Array.IndexOf(values, value);
                return names[index < 0 ? 0 : index];
            }, name => values[names.IndexOf(name)]);
        }

        public void Refresh()
        {
            foreach (var refresher in _refreshers) refresher();
        }

        private BaseField<TField> Add<T, TField>(VisualElement parent, SettingKey<T> key, BaseField<TField> field, string labelKey,
            Func<T, TField> toField, Func<TField, T> fromField)
        {
            var tipKey = labelKey + ".tip";
            field.label = _text.Get(labelKey);
            if (_text.Has(tipKey)) field.tooltip = _text.Get(tipKey);
            field.Class("np-field");
            field.RegisterValueChangedCallback(change =>
            {
                if (change.target == field) Save(() => Write(key, fromField(change.newValue)));
            });

            var overrides = new Toggle { tooltip = _text.Get("settings.override.tip") }.Class("np-override");
            overrides.RegisterValueChangedCallback(change => Save(() =>
            {
                if (change.newValue) _store.SetProject(key, _store.GetGlobal(key));
                else _store.ClearProject(key);
            }));
            var row = new VisualElement().AddTo(parent);
            row.Add(field);
            row.Add(overrides);

            _refreshers.Add(() =>
            {
                var overridden = _store.TryGetProject(key, out var projectValue);
                row.EnableInClassList("np-overriding", _projectScope);
                overrides.Show(_projectScope);
                overrides.SetEnabled(key.ProjectScoped);
                overrides.SetValueWithoutNotify(overridden);
                field.SetEnabled(!_projectScope || overridden);
                field.SetValueWithoutNotify(toField(_projectScope && overridden ? projectValue : _store.GetGlobal(key)));
            });
            return field;
        }

        private void Write<T>(SettingKey<T> key, T value)
        {
            if (_projectScope) _store.SetProject(key, value);
            else _store.SetGlobal(key, value);
        }

        private void Save(Action action)
        {
            try
            {
                action();
            }
            catch (Exception e) when (e is System.IO.IOException || e is UnauthorizedAccessException)
            {
                _onError(_text.Get("settings.saveFailed"));
            }
            Refresh();
        }
    }
}
