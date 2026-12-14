using System;
using System.Drawing;
using System.Windows.Forms;

namespace Clipard.App.Controls
{
    /// <summary>A compact animated-free toggle switch, themed for the dark UI.</summary>
    public sealed class ToggleSwitch : Control
    {
        private bool _checked;
        private bool _hover;

        public ToggleSwitch()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.Selectable, true);
            Size = new Size(44, 24);
            Cursor = Cursors.Hand;
            TabStop = true;
        }

        public event EventHandler CheckedChanged;

        public bool Checked
        {
            get => _checked;
            set
            {
                if (_checked == value) return;
                _checked = value;
                Invalidate();
                CheckedChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Theme.Theme.Prepare(g);

            var track = new Rectangle(0, (Height - 24) / 2, 44, 24);
            var trackColor = _checked
                ? (_hover ? Theme.Theme.AccentHover : Theme.Theme.Accent)
                : (_hover ? Theme.Theme.BorderStrong : Theme.Theme.Border);
            using (var path = Theme.Theme.RoundedRect(track, 12))
            using (var brush = new SolidBrush(trackColor))
            {
                g.FillPath(brush, path);
            }

            int knobX = _checked ? track.Right - 20 : track.Left + 4;
            var knob = new Rectangle(knobX, track.Top + 4, 16, 16);
            using (var brush = new SolidBrush(_checked ? Color.White : Theme.Theme.TextMuted))
            {
                g.FillEllipse(brush, knob);
            }
        }

        protected override void OnClick(EventArgs e)
        {
            Checked = !Checked;
            Focus();
            base.OnClick(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)
            {
                Checked = !Checked;
                e.Handled = true;
            }
            base.OnKeyDown(e);
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        internal void PerformToggle() => Checked = !Checked;

        protected override AccessibleObject CreateAccessibilityInstance()
        {
            return new ToggleAccessibleObject(this);
        }

        private sealed class ToggleAccessibleObject : ControlAccessibleObject
        {
            private readonly ToggleSwitch _owner;
            public ToggleAccessibleObject(ToggleSwitch owner) : base(owner) { _owner = owner; }
            public override AccessibleRole Role => AccessibleRole.CheckButton;
            public override string DefaultAction => _owner.Checked ? "Turn off" : "Turn on";
            public override void DoDefaultAction() => _owner.PerformToggle();
        }
    }
}
