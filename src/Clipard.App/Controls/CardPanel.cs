using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Clipard.App.Controls
{
    /// <summary>A flat panel with a rounded surface and a subtle border.</summary>
    public class CardPanel : Panel
    {
        public CardPanel()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            // BackColor is what child labels/controls inherit ambiently, so
            // it must match the painted fill (Surface), not the page behind.
            BackColor = Theme.Theme.Surface;
            Padding = new Padding(20);
        }

        public int CornerRadius { get; set; } = 12;
        public Color FillColor { get; set; } = Theme.Theme.Surface;
        public Color BorderColor { get; set; } = Theme.Theme.Border;
        public bool DrawBorder { get; set; } = true;

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            // Fill with the PARENT colour, not the card fill: filling the
            // whole square with FillColor squared off the card's rounded
            // corners and showed a box against the page. The rounded card
            // surface itself is drawn by PaintCardSurface in OnPaint.
            var parentColor = Parent != null ? Parent.BackColor : Theme.Theme.Background;
            using (var brush = new SolidBrush(parentColor))
            {
                e.Graphics.FillRectangle(brush, ClientRectangle);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Theme.Theme.Prepare(g);
            var bounds = new Rectangle(0, 0, Width - 1, Height - 1);
            if (bounds.Width <= 0 || bounds.Height <= 0) return;

            PaintCardSurface(g, bounds);

            base.OnPaint(e);
        }

        protected virtual void PaintCardSurface(Graphics g, Rectangle bounds)
        {
            using (var path = Theme.Theme.RoundedRect(bounds, CornerRadius))
            using (var fill = new SolidBrush(FillColor))
            {
                g.FillPath(fill, path);
                if (DrawBorder)
                {
                    using (var pen = new Pen(BorderColor))
                    {
                        g.DrawPath(pen, path);
                    }
                }
            }
        }
    }

    public class SurfacePanel : Panel
    {
        public SurfacePanel(Color color)
        {
            BackColor = color;
            DoubleBuffered = true;
        }
    }
}
