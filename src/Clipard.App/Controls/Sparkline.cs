using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Clipard.App.Controls
{
    /// <summary>Live throughput graph drawn from the most recent samples.</summary>
    public sealed class Sparkline : Control
    {
        private readonly Queue<double> _values = new Queue<double>();
        private readonly int _capacity;

        public Sparkline(int capacity = 80)
        {
            _capacity = Math.Max(8, capacity);
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.SupportsTransparentBackColor, true);
            LineColor = Theme.Theme.Accent;
            FillColor = Theme.Theme.WithAlpha(Theme.Theme.Accent, 44);
            BackColor = Theme.Theme.Background;
        }

        public Color LineColor { get; set; }
        public Color FillColor { get; set; }
        public double Maximum { get; set; } = 120;
        public string Unit { get; set; } = "fps";

        public void Push(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value) || value < 0) value = 0;
            _values.Enqueue(value);
            while (_values.Count > _capacity) _values.Dequeue();
            Invalidate();
        }

        public void Clear()
        {
            _values.Clear();
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Theme.Theme.Prepare(g);

            var bounds = ClientRectangle;
            if (bounds.Width < 8 || bounds.Height < 8) return;

            using (var grid = new Pen(Theme.Theme.Border, 1f))
            {
                for (int i = 1; i < 4; i++)
                {
                    int y = bounds.Height * i / 4;
                    g.DrawLine(grid, 0, y, bounds.Width, y);
                }
            }

            if (_values.Count < 2)
            {
                TextRenderer.DrawText(g, "Waiting for frames…", Theme.Theme.Body(8.5f), bounds,
                    Theme.Theme.TextFaint,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                return;
            }

            double max = Maximum;
            foreach (var value in _values) if (value > max) max = value * 1.1;

            var points = new List<PointF>(_values.Count);
            int index = 0;
            double step = (double)bounds.Width / Math.Max(1, _capacity - 1);
            int start = _capacity - _values.Count;
            foreach (var value in _values)
            {
                float x = (float)((start + index) * step);
                float y = (float)(bounds.Height - 4 - (value / max) * (bounds.Height - 10));
                points.Add(new PointF(x, y));
                index++;
            }

            var area = new List<PointF>(points);
            area.Add(new PointF(points[points.Count - 1].X, bounds.Height));
            area.Add(new PointF(points[0].X, bounds.Height));

            using (var fill = new SolidBrush(FillColor))
            {
                g.FillPolygon(fill, area.ToArray());
            }
            using (var pen = new Pen(LineColor, 2f))
            {
                pen.LineJoin = LineJoin.Round;
                g.DrawLines(pen, points.ToArray());
            }
        }
    }
}
