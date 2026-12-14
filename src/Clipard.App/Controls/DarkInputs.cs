using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace Clipard.App.Controls
{
    /// <summary>
    /// A drop-down that actually looks dark. The stock ComboBox closed face
    /// ignores BackColor under modern visual styles and renders white, which
    /// broke the whole dark shell; this control owner-draws everything and
    /// exposes the subset of the ComboBox surface the pages use.
    /// </summary>
    public sealed class DarkSelect : Control
    {
        public sealed class ItemCollection
        {
            private readonly List<object> _items = new List<object>();
            private readonly DarkSelect _owner;

            internal ItemCollection(DarkSelect owner) { _owner = owner; }

            public int Count => _items.Count;
            public object this[int index] => _items[index];

            public void Add(object item)
            {
                _items.Add(item);
                _owner.OnItemsChanged();
            }

            public void AddRange(IEnumerable<object> items)
            {
                foreach (var item in items) _items.Add(item);
                _owner.OnItemsChanged();
            }

            public void Clear()
            {
                _items.Clear();
                _owner.OnItemsChanged();
            }
        }

        private readonly ItemCollection _items;
        private int _selectedIndex = -1;
        private bool _hover;
        private bool _pressed;
        private Form _popup;
        private ListBox _popupList;

        public DarkSelect()
        {
            _items = new ItemCollection(this);
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
            Height = 32;
            Width = 180;
            Font = Theme.Theme.Body(9f);
            ForeColor = Theme.Theme.Text;
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
            TabStop = true;
            AccessibleDefaultActionDescription = "Choose an item";
        }

        public ItemCollection Items => _items;

        public int SelectedIndex
        {
            get => _selectedIndex;
            set
            {
                int clamped = _items.Count == 0 ? -1 : Math.Max(0, Math.Min(_items.Count - 1, value));
                if (clamped == _selectedIndex) { Invalidate(); return; }
                _selectedIndex = clamped;
                Invalidate();
                SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        public object SelectedItem => _selectedIndex >= 0 && _selectedIndex < _items.Count ? _items[_selectedIndex] : null;

        public override string Text
        {
            get => SelectedItem?.ToString() ?? string.Empty;
            set { /* Display only; selection is by index, like a drop-down list. */ }
        }

        public event EventHandler SelectedIndexChanged;

        private void OnItemsChanged()
        {
            if (_selectedIndex >= _items.Count) _selectedIndex = _items.Count - 1;
            Invalidate();
        }

        private void OpenPopup()
        {
            if (_items.Count == 0 || _popup != null) return;

            _popupList = new ListBox
            {
                Dock = DockStyle.Fill,
                BorderStyle = BorderStyle.None,
                BackColor = Theme.Theme.SurfaceAlt,
                ForeColor = Theme.Theme.Text,
                Font = Font,
                DrawMode = DrawMode.OwnerDrawFixed,
                ItemHeight = 28,
                IntegralHeight = false
            };
            _popupList.DrawItem += OnPopupDrawItem;
            _popupList.MouseClick += (sender, args) =>
            {
                int index = _popupList.IndexFromPoint(args.Location);
                if (index >= 0) { SelectedIndex = index; }
                ClosePopup();
            };
            for (int i = 0; i < _items.Count; i++) _popupList.Items.Add(_items[i]);
            if (_selectedIndex >= 0) _popupList.SelectedIndex = _selectedIndex;

            var screen = RectangleToScreen(new Rectangle(0, 0, Width, Height));
            int height = Math.Min(292, _items.Count * 28 + 4);
            var screenRect = Screen.PrimaryScreen.Bounds;
            int top = screen.Bottom + 2;
            if (top + height > screenRect.Bottom) top = Math.Max(screenRect.Top, screen.Top - height - 2);

            _popup = new Form
            {
                FormBorderStyle = FormBorderStyle.None,
                StartPosition = FormStartPosition.Manual,
                Location = new Point(screen.Left, top),
                Size = new Size(Math.Max(Width, 180), height),
                ShowInTaskbar = false,
                BackColor = Theme.Theme.Border
            };
            _popup.Padding = new Padding(1);
            _popup.Controls.Add(_popupList);
            int shownAt = Environment.TickCount;
            _popup.Deactivate += (sender, args) =>
            {
                // The form can report Deactivate during its own activation
                // focus shuffle; ignore that first beat so the popup survives.
                if (Environment.TickCount - shownAt < 400) return;
                ClosePopup();
            };
            _popup.KeyPreview = true;
            _popup.KeyDown += (sender, args) =>
            {
                if (args.KeyCode == Keys.Escape) ClosePopup();
                else if (args.KeyCode == Keys.Enter)
                {
                    if (_popupList.SelectedIndex >= 0) SelectedIndex = _popupList.SelectedIndex;
                    ClosePopup();
                }
            };
            // Owned by the main form (not a free-floating top-level window):
            // hiding or closing Clipard then hides/closes this popup too,
            // instead of leaving a stray drop-down on screen (the reported bug).
            var owner = FindForm();
            if (owner != null) _popup.Show(owner);
            else _popup.Show();
            _popup.Activate();
            _popupList.Focus();
        }

        private void OnPopupDrawItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= _popupList.Items.Count) return;
            bool selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
            bool current = e.Index == _selectedIndex;
            using (var brush = new SolidBrush(selected ? Theme.Theme.AccentDim : Theme.Theme.SurfaceAlt))
            {
                e.Graphics.FillRectangle(brush, e.Bounds);
            }
            Theme.Theme.Prepare(e.Graphics);
            var textRect = new Rectangle(e.Bounds.Left + 10, e.Bounds.Top, e.Bounds.Width - 16, e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, _popupList.Items[e.Index].ToString(), Font, textRect,
                selected || current ? Theme.Theme.Text : Theme.Theme.TextMuted,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        }

        /// <summary>Closes the open drop-down list, if any. Safe to call when already closed.</summary>
        public void ClosePopup()
        {
            if (_popup == null) return;
            var popup = _popup;
            _popup = null;
            _popupList = null;
            try { popup.Close(); popup.Dispose(); } catch { }
            if (IsHandleCreated && Visible) Focus();
        }

        public bool IsPopupOpen => _popup != null;

        /// <summary>Closes every open DarkSelect popup under a control tree (tray hide, exit, page switch).</summary>
        public static void ClosePopupsIn(Control root)
        {
            if (root == null) return;
            if (root is DarkSelect select) select.ClosePopup();
            foreach (Control child in root.Controls) ClosePopupsIn(child);
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            // Page switches and tray-hiding hide this control; its popup must go too.
            if (!Visible) ClosePopup();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Theme.Theme.Prepare(g);
            var bounds = new Rectangle(0, 0, Width - 1, Height - 1);
            Color fill = _pressed ? Theme.Theme.Surface : _hover || Focused ? Theme.Theme.SurfaceHover : Theme.Theme.SurfaceAlt;
            Color border = Focused ? Theme.Theme.Accent : _hover ? Theme.Theme.BorderStrong : Theme.Theme.Border;
            using (var path = Theme.Theme.RoundedRect(bounds, 6))
            using (var brush = new SolidBrush(fill))
            {
                g.FillPath(brush, path);
                using (var pen = new Pen(border)) g.DrawPath(pen, path);
            }

            var textRect = new Rectangle(10, 0, Math.Max(0, Width - 44), Height);
            TextRenderer.DrawText(g, Text, Font, textRect,
                Enabled ? Theme.Theme.Text : Theme.Theme.TextFaint,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);

            // Chevron
            int cx = Width - 22;
            int cy = Height / 2;
            using (var pen = new Pen(Theme.Theme.TextMuted, 1.6f) { LineJoin = LineJoin.Round })
            {
                g.DrawLines(pen, new[]
                {
                    new Point(cx - 5, cy - 2),
                    new Point(cx, cy + 3),
                    new Point(cx + 5, cy - 2)
                });
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            Theme.Theme.RoundRegion(this, 6);
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && Enabled)
            {
                _pressed = true;
                Focus();
                Invalidate();
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            bool wasPressed = _pressed;
            _pressed = false;
            Invalidate();
            base.OnMouseUp(e);
            if (wasPressed && e.Button == MouseButtons.Left && ClientRectangle.Contains(e.Location))
            {
                OpenPopup();
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (!Enabled) return;
            if (e.KeyCode == Keys.Down || e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space)
            {
                OpenPopup();
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.Right && _items.Count > 0)
            {
                SelectedIndex = Math.Min(_items.Count - 1, _selectedIndex + 1);
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.Left && _items.Count > 0)
            {
                SelectedIndex = Math.Max(0, _selectedIndex - 1);
                e.Handled = true;
            }
            base.OnKeyDown(e);
        }

        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override void Dispose(bool disposing)
        {
            if (disposing) ClosePopup();
            base.Dispose(disposing);
        }

        protected override AccessibleObject CreateAccessibilityInstance()
        {
            return new SelectAccessibleObject(this);
        }

        private sealed class SelectAccessibleObject : ControlAccessibleObject
        {
            private readonly DarkSelect _owner;
            public SelectAccessibleObject(DarkSelect owner) : base(owner) { _owner = owner; }
            public override AccessibleRole Role => AccessibleRole.ComboBox;
            public override string Name => _owner.Text;
            public override string Value => _owner.Text;
            public override string DefaultAction => "Open";
            public override void DoDefaultAction() => _owner.OpenPopup();
        }
    }

    /// <summary>A numeric editor with a dark face: text field plus up/down steppers.</summary>
    public sealed class DarkNumber : Panel
    {
        private readonly TextBox _edit;
        private readonly FlatButton _up;
        private readonly FlatButton _down;
        private decimal _value;
        private bool _syncing;

        public DarkNumber()
        {
            Height = 28;
            Width = 110;
            BackColor = Theme.Theme.SurfaceAlt;
            Minimum = 0;
            Maximum = 100;

            _edit = new TextBox
            {
                BorderStyle = BorderStyle.None,
                BackColor = Theme.Theme.SurfaceAlt,
                ForeColor = Theme.Theme.Text,
                Font = Theme.Theme.Body(9f),
                TextAlign = HorizontalAlignment.Right
            };
            _edit.KeyDown += (sender, args) =>
            {
                if (args.KeyCode == Keys.Enter) { Commit(); args.Handled = true; }
                else if (args.KeyCode == Keys.Up) { Step(1); args.Handled = true; }
                else if (args.KeyCode == Keys.Down) { Step(-1); args.Handled = true; }
            };
            _edit.Leave += (sender, args) => Commit();

            _up = new FlatButton { Text = "▲", Style = FlatButtonStyle.Subtle, Font = Theme.Theme.Body(7f) };
            _up.Click += (sender, args) => Step(1);
            _down = new FlatButton { Text = "▼", Style = FlatButtonStyle.Subtle, Font = Theme.Theme.Body(7f) };
            _down.Click += (sender, args) => Step(-1);

            Controls.Add(_edit);
            Controls.Add(_up);
            Controls.Add(_down);
            Resize += (sender, args) => LayoutChildren();
            LayoutChildren();
        }

        public decimal Minimum { get; set; }
        public decimal Maximum { get; set; }
        public decimal Increment { get; set; } = 1m;

        public decimal Value
        {
            get => _value;
            set
            {
                decimal clamped = Math.Max(Minimum, Math.Min(Maximum, value));
                if (clamped == _value && _edit.Text == Format(clamped)) return;
                _value = clamped;
                SyncText();
                if (!_syncing) ValueChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        public event EventHandler ValueChanged;

        private string Format(decimal value)
        {
            return value.ToString("0", CultureInfo.InvariantCulture);
        }

        private void SyncText()
        {
            _syncing = true;
            try { _edit.Text = Format(_value); }
            finally { _syncing = false; }
        }

        private void Step(int direction)
        {
            Commit();
            Value = _value + direction * Increment;
            if (!Enabled) return;
        }

        private void Commit()
        {
            if (decimal.TryParse(_edit.Text.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out decimal parsed))
            {
                Value = parsed;
            }
            else
            {
                SyncText();
            }
        }

        private void LayoutChildren()
        {
            if (_edit == null) return;
            _edit.Location = new Point(4, 6);
            _edit.Width = Math.Max(20, Width - 30);
            _up.Location = new Point(Width - 22, 2);
            _up.Size = new Size(20, 12);
            _down.Location = new Point(Width - 22, 15);
            _down.Size = new Size(20, 12);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Theme.Theme.Prepare(e.Graphics);
            using (var brush = new SolidBrush(Theme.Theme.SurfaceAlt))
            {
                e.Graphics.FillRectangle(brush, ClientRectangle);
            }
            using (var pen = new Pen(Focused ? Theme.Theme.Accent : Theme.Theme.Border))
            {
                e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
            }
            base.OnPaint(e);
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            _edit.Enabled = Enabled;
            _up.Enabled = Enabled;
            _down.Enabled = Enabled;
        }
    }

    /// <summary>Gradient hero surface for the instant-replay card.</summary>
    public sealed class GradientCard : CardPanel
    {
        public GradientCard()
        {
            BorderColor = Theme.Theme.Accent;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            // Parent colour only (see CardPanel): the gradient is drawn
            // clipped to the rounded path in PaintCardSurface, so filling
            // the whole square here would square the corners off again.
            var parentColor = Parent != null ? Parent.BackColor : Theme.Theme.Background;
            using (var brush = new SolidBrush(parentColor))
            {
                e.Graphics.FillRectangle(brush, ClientRectangle);
            }
        }

        protected override void PaintCardSurface(Graphics g, Rectangle bounds)
        {
            using (var path = Theme.Theme.RoundedRect(bounds, CornerRadius))
            {
                var state = g.Save();
                g.SetClip(path);
                using (var brush = new LinearGradientBrush(bounds, Theme.Theme.Accent, Color.FromArgb(59, 101, 246), LinearGradientMode.ForwardDiagonal))
                {
                    g.FillPath(brush, path);
                }
                using (var glow = new SolidBrush(Color.FromArgb(42, 255, 255, 255)))
                {
                    g.FillEllipse(glow, Width - 280, -110, 300, 300);
                }
                using (var glow = new SolidBrush(Color.FromArgb(26, 255, 255, 255)))
                {
                    g.FillEllipse(glow, Width - 110, 30, 190, 190);
                }
                using (var glow = new SolidBrush(Color.FromArgb(22, 255, 255, 255)))
                {
                    g.FillEllipse(glow, Width / 2 - 60, Height - 80, 160, 160);
                }
                g.Restore(state);
                if (DrawBorder)
                {
                    using (var pen = new Pen(Color.FromArgb(90, 255, 255, 255)))
                    {
                        g.DrawPath(pen, path);
                    }
                }
            }
        }
    }

    /// <summary>A slim owner-drawn vertical scrollbar that matches the dark shell.</summary>
    public sealed class DarkScrollbar : Control
    {
        private int _minimum;
        private int _maximum = 100;
        private int _largeChange = 10;
        private int _value;
        private bool _hover;
        private bool _dragging;
        private int _dragOffset;

        public DarkScrollbar()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.SupportsTransparentBackColor, true);
            Width = 12;
            BackColor = Theme.Theme.Background;
            TabStop = false;
        }

        public int Minimum { get => _minimum; set { _minimum = value; Invalidate(); } }
        public int Maximum { get => _maximum; set { _maximum = value; _value = ClampValue(_value); Invalidate(); } }
        public int LargeChange { get => _largeChange; set { _largeChange = Math.Max(1, value); Invalidate(); } }

        public int Value
        {
            get => _value;
            set
            {
                int clamped = ClampValue(value);
                if (clamped == _value) return;
                _value = clamped;
                Invalidate();
                ValueChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        public event EventHandler ValueChanged;

        private int ClampValue(int value)
        {
            int max = Math.Max(_minimum, _maximum - _largeChange + 1);
            return Math.Max(_minimum, Math.Min(max, value));
        }

        private Rectangle ThumbRect()
        {
            int range = Math.Max(1, _maximum - _largeChange + 1 - _minimum);
            int travel = Math.Max(0, Height - ThumbHeight() - 4);
            int top = 2 + (int)Math.Round((double)(_value - _minimum) / range * travel);
            return new Rectangle(2, top, Math.Max(4, Width - 4), ThumbHeight());
        }

        private int ThumbHeight()
        {
            int range = Math.Max(1, _maximum - _minimum + _largeChange);
            int h = (int)Math.Round((double)Height * _largeChange / range);
            return Math.Max(36, Math.Min(Math.Max(36, Height - 4), h));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Theme.Theme.Prepare(g);
            var thumb = ThumbRect();
            Color fill = _dragging ? Theme.Theme.Accent : _hover ? Theme.Theme.BorderStrong : Theme.Theme.SurfaceHover;
            using (var path = Theme.Theme.RoundedRect(thumb, Math.Min(thumb.Width / 2, 6)))
            using (var brush = new SolidBrush(fill))
            {
                g.FillPath(brush, path);
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            var thumb = ThumbRect();
            if (thumb.Contains(e.Location))
            {
                _dragging = true;
                _dragOffset = e.Y - thumb.Top;
            }
            else if (e.Y < thumb.Top)
            {
                Value -= LargeChange;
            }
            else
            {
                Value += LargeChange;
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            _hover = true;
            if (!_dragging) return;
            int range = Math.Max(1, _maximum - _largeChange + 1 - _minimum);
            int travel = Math.Max(1, Height - ThumbHeight() - 4);
            double fraction = (double)(e.Y - _dragOffset - 2) / travel;
            Value = _minimum + (int)Math.Round(fraction * range);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            _dragging = false;
            Invalidate();
            base.OnMouseUp(e);
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; _dragging = false; Invalidate(); base.OnMouseLeave(e); }
    }
}
