using System;
using System.Drawing;
using System.Windows.Forms;
using Clipard.App.Controls;

namespace Clipard.App.Pages
{
    /// <summary>
    /// A scrollable page: a vertical stack of cards scrolled by a slim
    /// owner-drawn dark scrollbar (the native panel scrollbar renders as a
    /// thick white bar under modern visual styles).
    /// </summary>
    public class PageBase : UserControl
    {
        protected readonly Panel ContentScroll;
        protected readonly TableLayoutPanel Stack;
        protected readonly DarkScrollbar ScrollBar;
        private readonly System.Windows.Forms.Timer _scrollTimer;
        private int _scrollTarget;
        private bool _scrollAnimating;

        protected PageBase()
        {
            Dock = DockStyle.Fill;
            BackColor = Theme.Theme.Background;
            DoubleBuffered = true;

            ContentScroll = new Panel
            {
                Dock = DockStyle.Fill,
                AutoScroll = false,
                BackColor = Theme.Theme.Background,
                Padding = new Padding(0, 0, 4, 20)
            };

            Stack = new TableLayoutPanel
            {
                ColumnCount = 1,
                AutoSize = false,
                Dock = DockStyle.None,
                Location = new Point(0, 0),
                BackColor = Theme.Theme.Background,
                Padding = new Padding(0),
                Margin = new Padding(0)
            };
            Stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));

            ScrollBar = new DarkScrollbar
            {
                Dock = DockStyle.Right,
                Width = 12,
                Visible = false
            };
            ScrollBar.ValueChanged += (sender, args) =>
            {
                if (!_scrollAnimating) _scrollTarget = ScrollBar.Value;
                ApplyScroll();
            };
            _scrollTimer = new System.Windows.Forms.Timer { Interval = 16 };
            _scrollTimer.Tick += (sender, args) =>
            {
                if (!Visible) { _scrollAnimating = false; _scrollTimer.Stop(); return; }
                int diff = _scrollTarget - ScrollBar.Value;
                if (diff == 0) { _scrollAnimating = false; _scrollTimer.Stop(); return; }
                int step = (int)Math.Ceiling(Math.Abs(diff) * 0.3);
                if (step < 1) step = 1;
                _scrollAnimating = true;
                ScrollBar.Value = ScrollBar.Value + Math.Sign(diff) * Math.Min(step, Math.Abs(diff));
                _scrollAnimating = false;
                if (ScrollBar.Value == _scrollTarget) _scrollTimer.Stop();
            };

            ContentScroll.Controls.Add(Stack);
            ContentScroll.Controls.Add(ScrollBar);
            Controls.Add(ContentScroll);

            ContentScroll.Resize += (sender, args) => { SyncWidth(); UpdateScrollBar(); };
            Stack.Resize += (sender, args) => UpdateScrollBar();
            HandleCreated += (sender, args) => { HookWheel(this); SyncWidth(); UpdateScrollBar(); };
            Load += (sender, args) => { HookWheel(this); SyncWidth(); UpdateScrollBar(); };
            VisibleChanged += (sender, args) => { if (Visible) { SyncWidth(); UpdateScrollBar(); } };
            SyncWidth();
        }

        private void SyncWidth()
        {
            if (ContentScroll == null || Stack == null) return;
            int bar = ScrollBar.Visible ? ScrollBar.Width : 0;
            int width = ContentScroll.ClientSize.Width - bar - ContentScroll.Padding.Right - 2;
            Stack.Width = Math.Max(480, width);
            Stack.Left = 0;
        }

        private bool _updatingScroll;

        private void UpdateScrollBar()
        {
            if (ScrollBar == null || ContentScroll == null || _updatingScroll) return;
            _updatingScroll = true;
            try
            {
                // Width first (row heights depend on it), then measure content.
                SyncWidth();
                try { Stack.PerformLayout(); } catch { }
                int content = 0;
                foreach (Control child in Stack.Controls)
                {
                    content = Math.Max(content, child.Bottom + child.Margin.Bottom);
                }
                if (Stack.Height != content) Stack.Height = Math.Max(0, content);

                int viewport = ContentScroll.ClientSize.Height - ContentScroll.Padding.Bottom;
                bool needs = content > viewport + 2;

                ScrollBar.Minimum = 0;
                ScrollBar.LargeChange = Math.Max(10, viewport);
                ScrollBar.Maximum = Math.Max(1, content - viewport + ScrollBar.LargeChange - 1);

                if (needs != ScrollBar.Visible)
                {
                    ScrollBar.Visible = needs;
                    SyncWidth();
                }

                int maxValue = Math.Max(0, content - viewport);
                if (ScrollBar.Value > maxValue) ScrollBar.Value = maxValue;
                ApplyScroll();
            }
            finally
            {
                _updatingScroll = false;
            }
        }

        private void ApplyScroll()
        {
            if (Stack == null) return;
            Stack.Top = -ScrollBar.Value;
        }

        private void OnWheel(object sender, MouseEventArgs e)
        {
            if (!Visible || !ScrollBar.Visible) return;
            int step = Math.Max(36, ScrollBar.LargeChange / 8);
            int notches = Math.Abs(e.Delta) / 120;
            if (notches < 1) notches = 1;
            int delta = (e.Delta > 0 ? -step : step) * notches;
            if (!Theme.Theme.AnimationsEnabled)
            {
                _scrollTimer.Stop();
                ScrollBar.Value = ScrollBar.Value + delta;
                return;
            }
            int maxValue = Math.Max(ScrollBar.Minimum, ScrollBar.Maximum - ScrollBar.LargeChange + 1);
            _scrollTarget = Math.Max(ScrollBar.Minimum, Math.Min(maxValue, _scrollTarget + delta));
            _scrollTimer.Start();
        }

        private void HookWheel(Control control)
        {
            if (control == null) return;
            if (control.Tag as string != "wheel-hooked")
            {
                control.MouseWheel += OnWheel;
                control.Tag = "wheel-hooked";
            }
            foreach (Control child in control.Controls) HookWheel(child);
        }

        protected T Add<T>(T control, int bottomMargin = 14) where T : Control
        {
            control.Dock = DockStyle.Fill;
            control.Margin = new Padding(0, 0, 0, bottomMargin);
            Stack.RowCount++;
            Stack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Stack.Controls.Add(control);
            HookWheel(control);
            if (IsHandleCreated)
            {
                BeginInvoke(new Action(() => { SyncWidth(); UpdateScrollBar(); }));
            }
            return control;
        }

        // No explicit BackColor on labels: they inherit the surface they sit
        // on (page Background, or Surface inside a card). Painting them all
        // Theme.Background put a visible dark square behind every piece of
        // text that lives on a card.
        protected static Label Label(string text, float size, Color color, FontStyle style = FontStyle.Regular)
        {
            return new Label
            {
                Text = text,
                AutoSize = true,
                Font = Theme.Theme.Body(size, style),
                ForeColor = color,
                Margin = new Padding(0)
            };
        }

        protected static Label Heading(string text, float size = 22f)
        {
            return new Label
            {
                Text = text,
                AutoSize = true,
                Font = Theme.Theme.Heading(size),
                ForeColor = Theme.Theme.Text,
                Margin = new Padding(0)
            };
        }

        protected static FlatButton Button(string text, FlatButtonStyle style, int width = 150)
        {
            return new FlatButton
            {
                Text = text,
                Style = style,
                Width = width,
                Height = 38
            };
        }

        protected static FlowLayoutPanel Row(params Control[] controls)
        {
            var row = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Margin = new Padding(0)
            };
            foreach (var control in controls)
            {
                control.Margin = new Padding(0, 0, 8, 0);
                row.Controls.Add(control);
            }
            return row;
        }
    }
}
