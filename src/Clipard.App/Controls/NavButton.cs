using System;
using System.Drawing;
using System.Windows.Forms;

namespace Clipard.App.Controls
{
    /// <summary>Sidebar navigation entry with an active accent bar.</summary>
    public sealed class NavButton : Control
    {
        private bool _active;
        private bool _hover;

        public NavButton(string text, string glyph)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Text = text;
            Glyph = glyph;
            Height = 42;
            Cursor = Cursors.Hand;
            Font = Theme.Theme.Body(10f, FontStyle.Regular);
        }

        public string Glyph { get; set; }
        public bool Active
        {
            get => _active;
            set { _active = value; Invalidate(); }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            Theme.Theme.RoundRegion(this, 8);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Theme.Theme.Prepare(g);
            var bounds = new Rectangle(0, 0, Width - 1, Height - 1);

            if (_active || _hover)
            {
                using (var path = Theme.Theme.RoundedRect(bounds, 8))
                using (var brush = new SolidBrush(_active ? Theme.Theme.SurfaceAlt : Theme.Theme.Surface))
                {
                    g.FillPath(brush, path);
                }
            }

            if (_active)
            {
                using (var brush = new SolidBrush(Theme.Theme.Accent))
                {
                    g.FillRectangle(brush, 0, 12, 3, Height - 24);
                }
            }

            var color = _active ? Theme.Theme.Text : Theme.Theme.TextMuted;
            var glyphRect = new Rectangle(16, 0, 26, Height);
            TextRenderer.DrawText(g, Glyph, Theme.Theme.Body(11f), glyphRect,
                _active ? Theme.Theme.Accent : color,
                TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix);

            var textRect = new Rectangle(50, 0, Width - 60, Height);
            TextRenderer.DrawText(g, Text, Font, textRect, color,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPrefix);
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        internal void PerformClick() => OnClick(EventArgs.Empty);

        protected override AccessibleObject CreateAccessibilityInstance()
        {
            return new NavAccessibleObject(this);
        }

        private sealed class NavAccessibleObject : ControlAccessibleObject
        {
            private readonly NavButton _owner;
            public NavAccessibleObject(NavButton owner) : base(owner) { _owner = owner; }
            public override AccessibleRole Role => AccessibleRole.PushButton;
            public override string DefaultAction => "Open";
            public override void DoDefaultAction() => _owner.PerformClick();
        }
    }
}
