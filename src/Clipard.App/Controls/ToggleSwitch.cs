using System;
using System.Drawing;
using System.Windows.Forms;

namespace Clipard.App.Controls
{
    /// <summary>A compact toggle switch, themed for the dark UI, with a short slide animation.</summary>
    public sealed class ToggleSwitch : Control
    {
        private bool _checked;
        private bool _hover;
        private double _knobFraction; // 0 = off position, 1 = on position (animated)
        private readonly System.Windows.Forms.Timer _animTimer;

        public ToggleSwitch()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Size = new Size(44, 24);
            Cursor = Cursors.Hand;
            TabStop = true;
            _animTimer = new System.Windows.Forms.Timer { Interval = 16 };
            _animTimer.Tick += (sender, args) =>
            {
                double target = _checked ? 1.0 : 0.0;
                double next = _knobFraction + (target - _knobFraction) * 0.35;
                if (Math.Abs(target - next) < 0.02) next = target;
                _knobFraction = next;
                Invalidate();
                if (_knobFraction == target) _animTimer.Stop();
            };
        }

        public event EventHandler CheckedChanged;

        public bool Checked
        {
            get => _checked;
            set
            {
                if (_checked == value) return;
                _checked = value;
                if (Theme.Theme.AnimationsEnabled && IsHandleCreated)
                {
                    _animTimer.Stop();
                    _animTimer.Start();
                }
                else
                {
                    _animTimer.Stop();
                    _knobFraction = value ? 1.0 : 0.0;
                }
                Invalidate();
                CheckedChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            Theme.Theme.RoundRegion(this, 12);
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

            int offX = track.Left + 4;
            int onX = track.Right - 20;
            int knobX = offX + (int)Math.Round((onX - offX) * _knobFraction);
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

        protected override void Dispose(bool disposing)
        {
            if (disposing) _animTimer.Dispose();
            base.Dispose(disposing);
        }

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
