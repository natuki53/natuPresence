using System;
using System.Collections.Generic;
using System.Linq;
using Natu.Presence.Localization;
using UnityEngine.UIElements;

namespace Natu.Presence.UI
{
    /// <summary>期間ごとの時間を示す棒グラフ。正確な値は、棒にマウスを重ねると表示する。</summary>
    internal sealed class ColumnChart : VisualElement
    {
        private const long Minute = 60_000;
        private static readonly long[] TickMinutes = { 5, 15, 30, 60, 120, 240, 480, 720, 1440, 2880, 6000, 12000, 24000 };

        private readonly VisualElement _axis = new VisualElement().Class("np-chart-axis");
        private readonly VisualElement _plot = new VisualElement().Class("np-chart-plot");
        private readonly VisualElement _labels = new VisualElement().Class("np-chart-labels");

        public ColumnChart()
        {
            this.Class("np-chart");
            var upper = new VisualElement().Class("np-chart-upper");
            upper.Add(_axis);
            upper.Add(_plot);
            Add(upper);
            Add(_labels);
        }

        /// <param name="labelEvery">横軸の見出しを何本おきに出すか。最後の棒を基準にする。</param>
        public void SetData(IReadOnlyList<(string Label, string Tip, long Ms)> bars, int labelEvery, Localizer text)
        {
            _axis.Clear();
            _plot.Clear();
            _labels.Clear();
            var step = TickStep(bars.Count == 0 ? 0 : bars.Max(b => b.Ms));
            var top = Math.Max(1, (long)Math.Ceiling((bars.Count == 0 ? 0 : bars.Max(b => b.Ms)) / (double)step)) * step;
            for (var value = 0L; value <= top; value += step)
            {
                var position = Length.Percent(100f * value / top);
                new VisualElement { style = { bottom = position }, pickingMode = PickingMode.Ignore }.Class("np-chart-grid").AddTo(_plot);
                var label = Ui.Text(value == 0 ? "0" : AxisText(value, text), "np-chart-tick").AddTo(_axis);
                label.style.bottom = position;
            }
            for (var i = 0; i < bars.Count; i++)
            {
                var slot = new VisualElement { tooltip = bars[i].Tip + "\n" + text.Duration(bars[i].Ms) }.Class("np-chart-slot").AddTo(_plot);
                if (bars[i].Ms > 0)
                    new VisualElement { style = { height = Length.Percent(100f * bars[i].Ms / top) } }.Class("np-chart-bar").AddTo(slot);
                var labelSlot = new VisualElement().Class("np-chart-label-slot").AddTo(_labels);
                if ((bars.Count - 1 - i) % labelEvery == 0)
                    Ui.Text(bars[i].Label, "np-chart-label").AddTo(labelSlot).EnableInClassList("np-chart-label-last", labelEvery > 1 && i == bars.Count - 1);
            }
        }

        internal static long TickStep(long max)
        {
            foreach (var minutes in TickMinutes)
                if (max <= minutes * Minute * 4) return minutes * Minute;
            return TickMinutes[TickMinutes.Length - 1] * Minute;
        }

        private static string AxisText(long ms, Localizer text) =>
            ms % (60 * Minute) != 0 ? text.Format("time.minutes", ms / Minute) : text.Format("time.axisHours", ms / (60 * Minute));
    }

    /// <summary>名前・割合・値を並べた横棒の一覧。</summary>
    internal sealed class BarList : VisualElement
    {
        public BarList() => this.Class("np-bars");

        public void SetData(IReadOnlyList<(string Name, long Ms)> rows, Localizer text)
        {
            Clear();
            var max = rows.Count == 0 ? 1 : Math.Max(1, rows.Max(r => r.Ms));
            foreach (var (name, ms) in rows)
            {
                var row = new VisualElement { tooltip = name + "\n" + text.Duration(ms) }.Class("np-bars-row").AddTo(this);
                Ui.Text(name, "np-bars-name").AddTo(row);
                var track = new VisualElement().Class("np-bars-track").AddTo(row);
                new VisualElement { style = { width = Length.Percent(100f * ms / max) } }.Class("np-bars-fill").AddTo(track);
                Ui.Text(text.Duration(ms), "np-bars-value").AddTo(row);
            }
        }
    }

    /// <summary>全体に占める割合を 1 本の帯で示す。色だけに頼らないように、凡例に値も書く。</summary>
    internal sealed class SplitBar : VisualElement
    {
        private readonly VisualElement _bar = new VisualElement().Class("np-split");
        private readonly VisualElement _legend = new VisualElement().Class("np-legend");

        public SplitBar()
        {
            Add(_bar);
            Add(_legend);
        }

        public void SetData(IReadOnlyList<(string Name, string Class, long Ms)> parts, Localizer text)
        {
            _bar.Clear();
            _legend.Clear();
            var total = Math.Max(1, parts.Sum(p => p.Ms));
            foreach (var (name, style, ms) in parts)
            {
                if (ms <= 0) continue;
                var value = $"{text.Duration(ms)} ({(100.0 * ms / total).ToString("0", text.Culture)}%)";
                new VisualElement { tooltip = name + "\n" + value, style = { flexGrow = ms / (float)total } }.Class("np-split-part", style)
                    .AddTo(_bar).EnableInClassList("np-gap", _bar.childCount > 1);
                Ui.Row(new VisualElement().Class("np-swatch", style), Ui.Text(name, "np-legend-name"), Ui.Text(value)).Class("np-legend-item").AddTo(_legend);
            }
        }
    }
}
