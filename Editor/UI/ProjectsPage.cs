using System;
using System.Collections.Generic;
using System.Linq;
using Natu.Presence.Localization;
using Natu.Presence.Storage;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine.UIElements;

namespace Natu.Presence.UI
{
    internal sealed class ProjectsPage : PresencePage
    {
        private readonly Action<string> _notify;
        private readonly ToolbarSearchField _search = new ToolbarSearchField();
        private readonly Toggle _showArchived;
        private readonly MultiColumnListView _list;
        private readonly VisualElement _detail;
        private readonly TextField _name;
        private readonly Label _summary;
        private readonly Toggle _archived;
        private readonly Button _merge;
        private readonly ColumnChart _chart = new ColumnChart();
        private readonly VisualElement _sessions = new VisualElement();
        private List<ProjectSummary> _all = new List<ProjectSummary>();
        private List<ProjectSummary> _visible = new List<ProjectSummary>();
        private string _selectedId;

        public ProjectsPage(PresenceRuntime runtime, Localizer text, Action<string> notify) : base(runtime, text)
        {
            _notify = notify;
            _showArchived = new Toggle { text = L.Get("projects.showArchived") };
            Ui.Row(_search.Class("np-search"), _showArchived).Class("np-toolbar").AddTo(contentContainer);
            _search.RegisterValueChangedCallback(_ => Filter());
            _showArchived.RegisterValueChangedCallback(_ => Filter());

            _list = new MultiColumnListView { fixedItemHeight = 22, sortingEnabled = true, selectionType = SelectionType.Single }.Class("np-list");
            AddColumn("name", "projects.name", 180, true, p => p.Project.DisplayName);
            AddColumn("kind", "projects.kind", 90, false, p => L.Get("kind." + p.Project.Kind));
            AddColumn("last", "projects.lastActive", 100, false, p => UnixTime.FromMs(p.Project.LastActiveUtc).ToLocalTime().ToString("d", L.Culture));
            AddColumn("total", "projects.total", 100, false, p => L.Duration(p.WorkMs));
            _list.columnSortingChanged += Filter;
            _list.selectionChanged += items => Select((items.FirstOrDefault() as ProjectSummary)?.Project.Id);
            Add(_list);

            _detail = Ui.Section(contentContainer, L.Get("projects.detail")).Class("np-detail");
            _name = new TextField(L.Get("projects.displayName")) { isDelayed = true, maxLength = 100, tooltip = L.Get("projects.displayName.tip") }
                .Class("np-field").AddTo(_detail);
            _name.RegisterValueChangedCallback(change => Runtime.RenameProject(_selectedId, change.newValue, ShowError));
            _summary = Ui.Text("", "np-paragraph").AddTo(_detail);
            _detail.Add(_chart);
            Ui.Text(L.Get("projects.recent"), "np-subheading").AddTo(_detail);
            _detail.Add(_sessions);
            _archived = new Toggle(L.Get("projects.archive")) { tooltip = L.Get("projects.archive.tip") }.Class("np-field").AddTo(_detail);
            _archived.RegisterValueChangedCallback(change =>
            {
                var id = _selectedId;
                Runtime.History.Change(store => store.SetArchived(id, change.newValue), null, ShowError);
            });
            _merge = new Button(Merge) { text = L.Get("projects.merge"), tooltip = L.Get("projects.merge.tip") };
            Ui.Field(L.Get("projects.history"), Ui.Button(L.Get("projects.delete"), Delete), _merge).AddTo(_detail);
        }

        private void AddColumn(string name, string titleKey, float width, bool stretch, Func<ProjectSummary, string> value) => _list.columns.Add(new Column
        {
            name = name, title = L.Get(titleKey), width = width, stretchable = stretch, sortable = true,
            makeCell = () => Ui.Text("", "np-cell"),
            bindCell = (element, index) => ((Label)element).text = value(_visible[index]),
        });

        public override void Refresh() => Runtime.History.Run(store => store?.GetProjects(), projects =>
        {
            if (projects == null) return;
            _all = projects;
            Filter();
        }, ShowError);

        private void Filter()
        {
            var query = _search.value ?? "";
            IEnumerable<ProjectSummary> rows = _all.Where(p =>
                (_showArchived.value || !p.Project.Archived) &&
                p.Project.DisplayName.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0);
            foreach (var sort in _list.sortedColumns.Reverse())
            {
                Func<ProjectSummary, IComparable> key;
                switch (sort.columnName)
                {
                    case "name": key = p => p.Project.DisplayName; break;
                    case "kind": key = p => (int)p.Project.Kind; break;
                    case "last": key = p => p.Project.LastActiveUtc; break;
                    default: key = p => p.WorkMs; break;
                }
                rows = sort.direction == SortDirection.Ascending ? rows.OrderBy(key) : rows.OrderByDescending(key);
            }
            _visible = rows.ToList();
            _list.itemsSource = _visible;
            _list.RefreshItems();
            var index = _visible.FindIndex(p => p.Project.Id == _selectedId);
            if (index < 0) _list.ClearSelection();
            else _list.SetSelectionWithoutNotify(new[] { index });
            Select(index < 0 ? null : _selectedId);
        }

        private void Select(string id)
        {
            _selectedId = id;
            var project = _all.Find(p => p.Project.Id == id);
            _detail.Show(project != null);
            if (project == null) return;
            _name.SetValueWithoutNotify(project.Project.DisplayName);
            _archived.SetValueWithoutNotify(project.Project.Archived);
            _merge.Show(Runtime.Project != null && id != Runtime.Project.Id);
            _summary.text = L.Format("projects.summary", L.Duration(project.WorkMs), L.Duration(project.AwayMs), L.Duration(project.ProcessingMs),
                project.Sessions, project.Builds, project.Uploads, UnixTime.FromMs(project.Project.CreatedUtc).ToLocalTime().ToString("d", L.Culture));

            var zone = TimeZoneInfo.Local;
            var from = HistoryStatistics.SlotOf(DateTime.Today.AddDays(-29), zone);
            Runtime.History.Run(store => store == null ? default : (store.GetSlots(from, long.MaxValue, id), store.GetSessions(id, 5, 0)), result =>
            {
                if (_selectedId != id || result.Item1 == null) return;
                _chart.SetData(DashboardPage.BarLabels(
                    HistoryStatistics.Bars(result.Item1, StatisticsUnit.Day, 30, DateTime.Now, zone), StatisticsUnit.Day, L), 7, L);
                _sessions.Clear();
                foreach (var session in result.Item2)
                    Ui.Field(HistoryPage.Period(session, L), Ui.Text(L.Duration(session.WorkMs))).AddTo(_sessions);
            }, ShowError);
        }

        private void Merge()
        {
            var target = _all.Find(p => p.Project.Id == _selectedId);
            if (target == null || !EditorUtility.DisplayDialog(Product.Name,
                    L.Format("projects.merge.confirm", Runtime.Project.DisplayName, target.Project.DisplayName), L.Get("projects.merge.ok"), L.Get("cancel"))) return;
            Runtime.LinkProject(target.Project.Id, ShowError);
        }

        private void Delete()
        {
            var target = _all.Find(p => p.Project.Id == _selectedId);
            if (target == null || !EditorUtility.DisplayDialog(Product.Name,
                    L.Format("projects.delete.confirm", target.Project.DisplayName, L.Duration(target.WorkMs)), L.Get("projects.delete.ok"), L.Get("cancel"))) return;
            Runtime.DeleteHistory(target.Project.Id, ShowError);
        }

        private void ShowError(Exception error) => _notify(L.Get("error.operation"));
    }
}
