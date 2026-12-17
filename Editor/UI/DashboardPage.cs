using System;
using System.Collections.Generic;
using System.Linq;
using Natu.Presence.Localization;
using Natu.Presence.Storage;
using UnityEngine.UIElements;

namespace Natu.Presence.UI
{
    internal sealed class DashboardPage : PresencePage
    {
        private const long RefreshIntervalMs = 60_000;
        private const int TopProjects = 8;

        private sealed class Data
        {
            public HistoryTotals Totals;
            public List<ProjectSummary> Projects;
            public List<TimeSlot> Slots;
        }

        private readonly Label _today, _week, _month, _total, _projects, _sessions, _builds, _uploads;
        private readonly DropdownField _unit;
        private readonly ColumnChart _chart = new ColumnChart();
        private readonly BarList _byProject = new BarList();
        private readonly SplitBar _byKind = new SplitBar();
        private readonly VisualElement _charts = new VisualElement();
        private readonly Label _empty;
        private Data _data;
        private bool _loading;
        private long _nextRefresh;

        public DashboardPage(PresenceRuntime runtime, Localizer text) : base(runtime, text)
        {
            var tiles = new VisualElement().Class("np-tiles").AddTo(contentContainer);
            _today = Tile(tiles, "dashboard.today", true);
            _week = Tile(tiles, "dashboard.week", true);
            _month = Tile(tiles, "dashboard.month", true);
            _total = Tile(tiles, "dashboard.total", true);
            _projects = Tile(tiles, "dashboard.projects", false);
            _sessions = Tile(tiles, "dashboard.sessions", false);
            _builds = Tile(tiles, "dashboard.builds", false);
            _uploads = Tile(tiles, "dashboard.uploads", false);

            _empty = Ui.Text(L.Get("dashboard.empty"), "np-paragraph", "np-dim").AddTo(contentContainer);
            Add(_charts);

            var time = Ui.Section(_charts, L.Get("dashboard.time"));
            var units = new List<string> { L.Get("unit.day"), L.Get("unit.week"), L.Get("unit.month") };
            _unit = new DropdownField(L.Get("dashboard.unit"), units, 0).Class("np-field").AddTo(time);
            _unit.RegisterValueChangedCallback(_ => DrawChart());
            time.Add(_chart);

            Ui.Section(_charts, L.Get("dashboard.byProject")).Add(_byProject);
            Ui.Section(_charts, L.Get("dashboard.byKind")).Add(_byKind);
        }

        private Label Tile(VisualElement parent, string labelKey, bool isTime)
        {
            var slot = new VisualElement().Class("np-tile-slot").AddTo(parent);
            var tile = new VisualElement().Class("np-box").AddTo(slot);
            Ui.Text(L.Get(labelKey), "np-tile-label").AddTo(tile);
            var value = Ui.Text("–", "np-tile-value").AddTo(tile);
            if (isTime) tile.tooltip = L.Get("dashboard.work.tip");
            return value;
        }

        public override void Tick()
        {
            if (Runtime.Clock.Stamp >= _nextRefresh) Refresh();
        }

        public override void Refresh()
        {
            if (_loading || Runtime.History.Status == HistoryStatus.Failed) return;
            _loading = true;
            _nextRefresh = Runtime.Clock.Stamp + RefreshIntervalMs;
            Runtime.SaveUnsavedTime();
            var zone = TimeZoneInfo.Local;
            var from = HistoryStatistics.SlotOf(HistoryStatistics.StartOf(StatisticsUnit.Month, DateTime.Now).AddMonths(-11), zone);
            Runtime.History.Run(store => store == null ? null : new Data
            {
                Totals = store.GetTotals(), Projects = store.GetProjects(), Slots = store.GetSlots(from, long.MaxValue),
            }, data =>
            {
                _loading = false;
                if (data == null) return;
                _data = data;
                Draw();
            }, _ => _loading = false);
        }

        private void Draw()
        {
            var zone = TimeZoneInfo.Local;
            var now = DateTime.Now;
            var unsaved = Runtime.UnsavedWorkMs;
            string Since(StatisticsUnit unit) =>
                L.Duration(HistoryStatistics.WorkSince(_data.Slots, HistoryStatistics.StartOf(unit, now), zone) + unsaved);

            _today.text = Since(StatisticsUnit.Day);
            _week.text = Since(StatisticsUnit.Week);
            _month.text = Since(StatisticsUnit.Month);
            _total.text = L.Duration(_data.Totals.WorkMs + unsaved);
            _projects.text = Number(_data.Totals.Projects);
            _sessions.text = Number(_data.Totals.Sessions);
            _builds.text = Number(_data.Totals.Builds);
            _uploads.text = Number(_data.Totals.Uploads);

            var any = _data.Totals.WorkMs > 0;
            _empty.Show(!any);
            _charts.Show(any);
            if (!any) return;

            DrawChart();
            var ranked = _data.Projects.Where(p => p.WorkMs > 0).OrderByDescending(p => p.WorkMs).ToList();
            var rows = ranked.Take(TopProjects).Select(p => (p.Project.DisplayName, p.WorkMs)).ToList();
            if (ranked.Count > TopProjects) rows.Add((L.Get("dashboard.others"), ranked.Skip(TopProjects).Sum(p => p.WorkMs)));
            _byProject.SetData(rows, L);

            long Sum(Func<ProjectKind, bool> match) => _data.Projects.Where(p => match(p.Project.Kind)).Sum(p => p.WorkMs);
            _byKind.SetData(new[]
            {
                (L.Get("kind.Avatar"), "np-avatar", Sum(k => k == ProjectKind.Avatar)),
                (L.Get("kind.World"), "np-world", Sum(k => k == ProjectKind.World)),
                (L.Get("kind.Other"), "np-other", Sum(k => k != ProjectKind.Avatar && k != ProjectKind.World)),
            }, L);
        }

        private void DrawChart()
        {
            if (_data == null) return;
            var unit = (StatisticsUnit)_unit.index;
            var count = unit == StatisticsUnit.Day ? 30 : 12;
            var bars = HistoryStatistics.Bars(_data.Slots, unit, count, DateTime.Now, TimeZoneInfo.Local);
            _chart.SetData(BarLabels(bars, unit, L), unit == StatisticsUnit.Day ? 7 : unit == StatisticsUnit.Week ? 3 : 1, L);
        }

        internal static List<(string, string, long)> BarLabels(List<StatisticsBar> bars, StatisticsUnit unit, Localizer text) => bars.Select(b =>
        {
            var label = b.Start.ToString(text.Get(unit == StatisticsUnit.Month ? "date.month" : "date.day"), text.Culture);
            var tip = unit == StatisticsUnit.Month ? b.Start.ToString(text.Get("date.yearMonth"), text.Culture)
                : unit == StatisticsUnit.Week ? text.Format("date.weekOf", b.Start.ToString("d", text.Culture))
                : b.Start.ToString("d", text.Culture);
            return (label, tip, b.WorkMs);
        }).ToList();

        private string Number(int value) => value.ToString("N0", L.Culture);
    }
}
