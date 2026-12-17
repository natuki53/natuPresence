using System;
using System.Collections.Generic;
using System.Linq;
using Natu.Presence.Localization;
using Natu.Presence.Storage;
using UnityEngine.UIElements;

namespace Natu.Presence.UI
{
    /// <summary>全プロジェクトのセッションを新しい順に並べる。</summary>
    internal sealed class HistoryPage : PresencePage
    {
        private const int PageSize = 100;

        private readonly DropdownField _filter;
        private readonly MultiColumnListView _list;
        private readonly Button _more;
        private readonly Label _empty;
        private readonly List<SessionRecord> _rows = new List<SessionRecord>();
        private Dictionary<string, string> _names = new Dictionary<string, string>();
        private List<string> _filterIds = new List<string> { null };
        private int _limit = PageSize;

        public HistoryPage(PresenceRuntime runtime, Localizer text) : base(runtime, text)
        {
            _filter = new DropdownField(L.Get("history.project"), new List<string> { L.Get("history.all") }, 0).Class("np-field").AddTo(contentContainer);
            _filter.RegisterValueChangedCallback(_ =>
            {
                _limit = PageSize;
                Refresh();
            });
            _list = new MultiColumnListView { fixedItemHeight = 22, selectionType = SelectionType.None }.Class("np-list");
            AddColumn("history.period", 190, false, s => Period(s, L) + State(s));
            AddColumn("projects.name", 116, true, s => _names.TryGetValue(s.ProjectId, out var name) ? name : "");
            AddColumn("history.work", 84, false, s => L.Duration(s.WorkMs));
            AddColumn("history.away", 60, false, s => L.Duration(s.AwayMs));
            AddColumn("history.processing", 68, false, s => L.Duration(s.ProcessingMs));
            AddColumn("history.builds", 48, false, s => s.Builds.ToString(L.Culture));
            AddColumn("history.uploads", 76, false, s => s.Uploads.ToString(L.Culture));
            Add(_list);
            _empty = Ui.Text(L.Get("history.empty"), "np-paragraph", "np-dim").AddTo(contentContainer);
            _more = Ui.Button(L.Get("history.more"), () =>
            {
                _limit += PageSize;
                Refresh();
            }).Class("np-more").AddTo(contentContainer);
        }

        private void AddColumn(string titleKey, float width, bool stretch, Func<SessionRecord, string> value) => _list.columns.Add(new Column
        {
            name = titleKey, title = L.Get(titleKey), width = width, minWidth = width, stretchable = stretch,
            makeCell = () => Ui.Text("", "np-cell"),
            bindCell = (element, index) =>
            {
                var label = (Label)element;
                label.text = label.tooltip = value(_rows[index]);
            },
        });

        private string State(SessionRecord session) =>
            session.State == SessionStatus.Open ? L.Get("history.open") : session.State == SessionStatus.Recovered ? L.Get("history.recovered") : "";

        internal static string Period(SessionRecord session, Localizer text)
        {
            var start = UnixTime.FromMs(session.StartedUtc).ToLocalTime();
            var end = UnixTime.FromMs(session.LastSeenUtc).ToLocalTime();
            // 日付をまたいでも 24 時間未満なら、終了は時刻だけで読み取れる。
            return $"{start.ToString("g", text.Culture)} – {end.ToString(end - start < TimeSpan.FromDays(1) ? "t" : "g", text.Culture)}";
        }

        public override void Refresh()
        {
            var id = _filterIds[Math.Max(0, Math.Min(_filter.index, _filterIds.Count - 1))];
            var limit = _limit;
            Runtime.History.Run(store => store == null ? default : (store.GetProjects(), store.GetSessions(id, limit + 1, 0)), result =>
            {
                if (result.Item1 == null) return;
                SetProjects(result.Item1, id);
                _rows.Clear();
                _rows.AddRange(result.Item2.Take(limit));
                _more.Show(result.Item2.Count > limit);
                _empty.Show(_rows.Count == 0);
                _list.Show(_rows.Count > 0);
                _list.itemsSource = _rows;
                _list.RefreshItems();
            }, _ => { });
        }

        private void SetProjects(List<ProjectSummary> projects, string selectedId)
        {
            _names = projects.ToDictionary(p => p.Project.Id, p => p.Project.DisplayName);
            _filterIds = new List<string> { null };
            var choices = new List<string> { L.Get("history.all") };
            foreach (var project in projects)
            {
                // 同じ名前のプロジェクトを選び分けられるように番号を付ける。
                var name = project.Project.DisplayName;
                for (var i = 2; choices.Contains(name); i++) name = $"{project.Project.DisplayName} ({i})";
                choices.Add(name);
                _filterIds.Add(project.Project.Id);
            }
            _filter.choices = choices;
            _filter.SetValueWithoutNotify(choices[Math.Max(0, _filterIds.IndexOf(selectedId))]);
        }
    }
}
