using System;
using System.Drawing;
using System.Windows.Forms;

namespace Clipard.App.Controls
{
    public enum FlatButtonStyle
    {
        Primary,
        Ghost,
        Subtle,
        Danger,
        OnGradient,
        GhostLight
    }

    /// <summary>
    /// Owner-drawn button: flat, rounded, with real hover and pressed states.
    /// The default WinForms button cannot be themed this far.
    /// </summary>
    public sealed class FlatButton : Control
    {
        private bool _hover;
        private bool _pressed;
        private FlatButtonStyle _style = FlatButtonStyle.Primary;

        public FlatButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            // Click is raised by OnMouseUp below. Base Control also raises it on
            // mouse-up when StandardClick is on, which fired every handler twice
            // (a toggle button started and immediately stopped capture).
            SetStyle(ControlStyles.StandardClick | ControlStyles.StandardDoubleClick, false);
            Height = 38;
            Font = Theme.Theme.Body(9.5f, FontStyle.Bold);
            ForeColor = Color.White;
            Cursor = Cursors.Hand;
            TabStop = true;
            AccessibleRole = AccessibleRole.PushButton;
        }

        public FlatButtonStyle Style
        {
            get => _style;
            set { _style = value; Invalidate(); }
        }

        private int _cornerRadius = 8;

        public int CornerRadius
        {
            get => _cornerRadius;
            set { _cornerRadius = value; Theme.Theme.RoundRegion(this, _cornerRadius); Invalidate(); }
        }
        public bool Busy { get; set; }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            Theme.Theme.RoundRegion(this, _cornerRadius);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Theme.Theme.Prepare(g);

            GetColors(out Color fill, out Color border, out Color text);
            if (Busy || !Enabled)
            {
                if (!Enabled && Style == FlatButtonStyle.OnGradient)
                {
                    // Match GhostLight's disabled treatment on the same card:
                    // a bright fill here read as enabled while capture was idle.
                    fill = Color.FromArgb(36, 255, 255, 255);
                    text = Color.FromArgb(170, 255, 255, 255);
                }
                else if (!Enabled && Style == FlatButtonStyle.GhostLight)
                {
                    fill = Color.FromArgb(28, 255, 255, 255);
                    text = Color.FromArgb(190, 255, 255, 255);
                }
                else
                {
                    text = Theme.Theme.TextFaint;
                    if (!Enabled) fill = Theme.Theme.SurfaceAlt;
                }
            }

            var bounds = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var path = Theme.Theme.RoundedRect(bounds, CornerRadius))
            using (var brush = new SolidBrush(fill))
            {
                g.FillPath(brush, path);
                if (border.A > 0)
                {
                    using (var pen = new Pen(border))
                    {
                        g.DrawPath(pen, path);
                    }
                }
            }

            var label = Busy ? "Working…" : Text;
            TextRenderer.DrawText(
                g, label, Font, bounds, text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            if (Focused && ShowFocusCues)
            {
                var focus = Rectangle.Inflate(bounds, -4, -4);
                ControlPaint.DrawFocusRectangle(g, focus, text, fill);
            }
        }

        private void GetColors(out Color fill, out Color border, out Color text)
        {
            border = Color.Transparent;
            text = ForeColor;

            switch (Style)
            {
                case FlatButtonStyle.Primary:
                    fill = _pressed ? Theme.Theme.AccentPressed : _hover ? Theme.Theme.AccentHover : Theme.Theme.Accent;
                    text = Color.White;
                    break;
                case FlatButtonStyle.Ghost:
                    fill = _pressed ? Theme.Theme.SurfaceHover : _hover ? Theme.Theme.SurfaceAlt : Color.Transparent;
                    border = _hover ? Theme.Theme.BorderStrong : Theme.Theme.Border;
                    text = Theme.Theme.Text;
                    break;
                case FlatButtonStyle.Danger:
                    fill = _hover || _pressed ? Theme.Theme.Red : Theme.Theme.RedDim;
                    text = _hover || _pressed ? Color.White : Theme.Theme.Red;
                    break;
                case FlatButtonStyle.OnGradient:
                    fill = _pressed ? Color.FromArgb(205, 214, 255) : _hover ? Color.FromArgb(235, 240, 255) : Color.White;
                    text = Theme.Theme.AccentPressed;
                    break;
                case FlatButtonStyle.GhostLight:
                    fill = _pressed ? Color.FromArgb(70, 255, 255, 255) : _hover ? Color.FromArgb(45, 255, 255, 255) : Color.FromArgb(18, 255, 255, 255);
                    border = _hover ? Color.White : Color.FromArgb(130, 255, 255, 255);
                    text = Color.White;
                    break;
                default:
                    fill = _pressed ? Theme.Theme.Surface : _hover ? Theme.Theme.SurfaceHover : Theme.Theme.SurfaceAlt;
                    text = Theme.Theme.Text;
                    break;
            }
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            _hover = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hover = false;
            _pressed = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                _pressed = true;
                Focus();
                Invalidate();
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (_pressed && e.Button == MouseButtons.Left && ClientRectangle.Contains(e.Location))
            {
                OnClick(EventArgs.Empty);
            }
            _pressed = false;
            Invalidate();
            base.OnMouseUp(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)
            {
                OnClick(EventArgs.Empty);
                e.Handled = true;
            }
            base.OnKeyDown(e);
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            Cursor = Enabled ? Cursors.Hand : Cursors.Default;
            Invalidate();
            base.OnEnabledChanged(e);
        }

        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        internal void PerformClick()
        {
            if (Enabled) OnClick(EventArgs.Empty);
        }

        protected override AccessibleObject CreateAccessibilityInstance()
        {
            return new FlatButtonAccessibleObject(this);
        }

        private sealed class FlatButtonAccessibleObject : ControlAccessibleObject
        {
            private readonly FlatButton _owner;

            public FlatButtonAccessibleObject(FlatButton owner) : base(owner)
            {
                _owner = owner;
            }

            public override AccessibleRole Role => AccessibleRole.PushButton;

            public override string DefaultAction => "Press";

            public override void DoDefaultAction()
            {
                _owner.PerformClick();
            }
        }
    }
}
