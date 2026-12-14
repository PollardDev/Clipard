using System;
using System.Drawing;
using System.Windows.Forms;

namespace Clipard.App.Controls
{
    /// <summary>A labelled statistic: big value, quiet caption, optional detail.</summary>
    public sealed class MetricTile : CardPanel
    {
        private readonly Label _value;
        private readonly Label _caption;
        private readonly Label _detail;

        public MetricTile(string caption)
        {
            Padding = new Padding(16, 12, 16, 12);
            Height = 92;

            _value = new Label
            {
                Text = "–",
                Font = Theme.Theme.Heading(19f),
                ForeColor = Theme.Theme.Text,
                BackColor = Theme.Theme.Surface,
                AutoSize = true,
                Location = new Point(16, 12)
            };
            _caption = new Label
            {
                Text = caption.ToUpperInvariant(),
                Font = Theme.Theme.Body(7.5f, FontStyle.Bold),
                ForeColor = Theme.Theme.TextMuted,
                BackColor = Theme.Theme.Surface,
                AutoSize = true,
                Location = new Point(17, 48)
            };
            _detail = new Label
            {
                Text = string.Empty,
                Font = Theme.Theme.Body(8f),
                ForeColor = Theme.Theme.TextFaint,
                BackColor = Theme.Theme.Surface,
                AutoSize = true,
                Location = new Point(17, 66)
            };

            Controls.Add(_value);
            Controls.Add(_caption);
            Controls.Add(_detail);
        }

        public Color ValueColor
        {
            get => _value.ForeColor;
            set => _value.ForeColor = value;
        }

        public void SetValue(string value, string detail = null)
        {
            _value.Text = value;
            if (detail != null) _detail.Text = detail;
        }
    }

    /// <summary>A settings section title with an optional one-line explanation.</summary>
    public sealed class SectionHeader : Panel
    {
        public SectionHeader(string title, string subtitle = null)
        {
            Height = string.IsNullOrEmpty(subtitle) ? 34 : 52;
            // Section headers live inside settings cards (Surface fill), so
            // match that; labels inherit it ambiently with no square behind.
            BackColor = Theme.Theme.Surface;

            var titleLabel = new Label
            {
                Text = title,
                Font = Theme.Theme.Title(11f),
                ForeColor = Theme.Theme.Text,
                AutoSize = true,
                Location = new Point(2, 4),
                BackColor = Color.Transparent
            };
            Controls.Add(titleLabel);

            if (!string.IsNullOrEmpty(subtitle))
            {
                Controls.Add(new Label
                {
                    Text = subtitle,
                    Font = Theme.Theme.Body(8.5f),
                    ForeColor = Theme.Theme.TextMuted,
                    AutoSize = true,
                    Location = new Point(2, 27),
                    BackColor = Color.Transparent
                });
            }
        }
    }

    /// <summary>One setting: title and explanation on the left, editor on the right.</summary>
    public sealed class SettingRow : Panel
    {
        private readonly Label _title;
        private readonly Label _description;

        public SettingRow(string title, string description, Control editor)
        {
            Height = 58;
            BackColor = Theme.Theme.Surface;
            Padding = new Padding(0);

            _title = new Label
            {
                Text = title,
                Font = Theme.Theme.Body(9.5f, FontStyle.Regular),
                ForeColor = Theme.Theme.Text,
                AutoSize = true,
                Location = new Point(0, 8),
                // Transparent, not the card colour: an opaque label paints a
                // square over whatever rounded control it happens to overlap.
                BackColor = Color.Transparent
            };
            _description = new Label
            {
                Text = description ?? string.Empty,
                Font = Theme.Theme.Body(8f),
                ForeColor = Theme.Theme.TextMuted,
                AutoSize = false,
                AutoEllipsis = true,
                Height = 16,
                Location = new Point(0, 29),
                BackColor = Color.Transparent,
                Visible = !string.IsNullOrEmpty(description)
            };

            Controls.Add(_title);
            Controls.Add(_description);

            if (editor != null)
            {
                editor.Anchor = AnchorStyles.Top | AnchorStyles.Right;
                editor.Location = new Point(Math.Max(0, Width - editor.Width - 2), (Height - editor.Height) / 2);
                Controls.Add(editor);
                // The editor is added last, which puts it at the back of the
                // z-order, so a long description label used to paint its text
                // and background across the combo face. Keep the editor on top.
                editor.BringToFront();
                Editor = editor;
            }
        }

        public Control Editor { get; }

        public string TitleText
        {
            get => _title.Text;
            set => _title.Text = value;
        }

        public string DescriptionText
        {
            get => _description.Text;
            set { _description.Text = value; _description.Visible = !string.IsNullOrEmpty(value); }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            int editorLeft = Editor != null ? Math.Max(0, Width - Editor.Width - 2) : Width;
            if (Editor != null)
            {
                Editor.Location = new Point(editorLeft, (Height - Editor.Height) / 2);
                // A transparent owner-drawn editor does not erase the pixels
                // it leaves behind when the anchored position changes, so a
                // resize used to leave a ghost of its text on the row. Repaint
                // the row (which paints the card surface) after moving it.
                Invalidate();
            }

            // Keep the text block clear of the editor. It used to run to its
            // natural width and pass underneath a right-aligned combo, which
            // painted a rectangle across the combo's rounded face. The base
            // Panel resizes during construction, before these fields exist.
            if (_title == null || _description == null) return;
            int textWidth = Math.Max(80, editorLeft - 8);
            _title.MaximumSize = new Size(textWidth, 0);
            _description.Width = textWidth;
            _description.Invalidate();
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            // Anchor layout runs after OnResize, so repaint here as well: the
            // final editor position must erase the surface it was painted on
            // during the previous layout pass.
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (var pen = new Pen(Theme.Theme.Border))
            {
                e.Graphics.DrawLine(pen, 0, Height - 1, Width, Height - 1);
            }
        }
    }

    /// <summary>A themed drop-down. Owner-drawn items plus a dark flat closed state.</summary>
    public sealed class DarkDropDown : ComboBox
    {
        public DarkDropDown()
        {
            DrawMode = DrawMode.OwnerDrawFixed;
            DropDownStyle = ComboBoxStyle.DropDownList;
            FlatStyle = FlatStyle.Flat;
            BackColor = Theme.Theme.SurfaceAlt;
            ForeColor = Theme.Theme.Text;
            Font = Theme.Theme.Body(9f);
            ItemHeight = 26;
            IntegralHeight = false;
            DropDownHeight = 260;
        }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= Items.Count) return;
            bool selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
            using (var background = new SolidBrush(selected ? Theme.Theme.AccentDim : Theme.Theme.SurfaceAlt))
            {
                e.Graphics.FillRectangle(background, e.Bounds);
            }
            TextRenderer.DrawText(
                e.Graphics,
                GetItemText(Items[e.Index]),
                Font,
                e.Bounds,
                selected ? Theme.Theme.Text : Theme.Theme.TextMuted,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPrefix |
                TextFormatFlags.EndEllipsis);
        }
    }
}
