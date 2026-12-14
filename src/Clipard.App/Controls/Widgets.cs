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
            BackColor = Theme.Theme.Background;

            var titleLabel = new Label
            {
                Text = title,
                Font = Theme.Theme.Title(11f),
                ForeColor = Theme.Theme.Text,
                AutoSize = true,
                Location = new Point(2, 4),
                BackColor = Theme.Theme.Background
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
                    BackColor = Theme.Theme.Background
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
                BackColor = Theme.Theme.Surface
            };
            _description = new Label
            {
                Text = description ?? string.Empty,
                Font = Theme.Theme.Body(8f),
                ForeColor = Theme.Theme.TextMuted,
                AutoSize = true,
                Location = new Point(0, 29),
                BackColor = Theme.Theme.Surface,
                Visible = !string.IsNullOrEmpty(description)
            };

            Controls.Add(_title);
            Controls.Add(_description);

            if (editor != null)
            {
                editor.Anchor = AnchorStyles.Top | AnchorStyles.Right;
                editor.Location = new Point(Math.Max(0, Width - editor.Width - 2), (Height - editor.Height) / 2);
                Controls.Add(editor);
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
            if (Editor != null)
            {
                Editor.Location = new Point(Math.Max(0, Width - Editor.Width - 2), (Height - Editor.Height) / 2);
            }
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
