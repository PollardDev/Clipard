using System;
using System.Drawing;
using System.Windows.Forms;

namespace Clipard.App.Controls
{
    /// <summary>A small rounded status badge, such as "LIVE" or "H.264".</summary>
    public sealed class Pill : Control
    {
        private string _text = string.Empty;

        public Pill()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            FillColor = Theme.Theme.AccentDim;
            TextColor = Theme.Theme.Accent;
            Font = Theme.Theme.Body(8f, FontStyle.Bold);
            Height = 22;
        }

        public Color FillColor { get; set; }
        public Color TextColor { get; set; }
        private int _cornerRadius = 11;

        public int CornerRadius
        {
            get => _cornerRadius;
            set { _cornerRadius = value; Theme.Theme.RoundRegion(this, _cornerRadius); Invalidate(); }
        }

        public override string Text
        {
            get => _text;
            set
            {
                _text = value ?? string.Empty;
                AutoWidth();
                Invalidate();
            }
        }

        public void SetColors(Color fill, Color text)
        {
            FillColor = fill;
            TextColor = text;
            Invalidate();
        }

        private void AutoWidth()
        {
            var size = TextRenderer.MeasureText(_text, Font);
            Width = Math.Max(Height, size.Width + 20);
        }

        protected override void OnFontChanged(EventArgs e)
        {
            base.OnFontChanged(e);
            AutoWidth();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            Theme.Theme.RoundRegion(this, _cornerRadius);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Theme.Theme.Prepare(g);
            var bounds = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var path = Theme.Theme.RoundedRect(bounds, CornerRadius))
            using (var brush = new SolidBrush(FillColor))
            {
                g.FillPath(brush, path);
            }
            TextRenderer.DrawText(g, _text, Font, bounds, TextColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
    }
}
