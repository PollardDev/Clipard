using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using Clipard.Core.Models;

namespace Clipard.App.Theme
{
    /// <summary>
    /// One place for Clipard's dark palette, fonts and rounded-rectangle helper,
    /// so every page and control stays visually consistent.
    /// </summary>
    public static class Theme
    {
        public static Color Background { get; set; } = Color.FromArgb(10, 12, 16);
        public static Color Sidebar { get; set; } = Color.FromArgb(13, 16, 22);
        public static Color Surface { get; set; } = Color.FromArgb(18, 21, 29);
        public static Color SurfaceAlt { get; set; } = Color.FromArgb(24, 28, 38);
        public static Color SurfaceHover { get; set; } = Color.FromArgb(31, 36, 49);
        public static Color Border { get; set; } = Color.FromArgb(36, 42, 56);
        public static Color BorderStrong { get; set; } = Color.FromArgb(52, 60, 78);
        public static Color Text { get; set; } = Color.FromArgb(232, 235, 242);
        public static Color TextMuted { get; set; } = Color.FromArgb(138, 146, 164);
        public static Color TextFaint { get; set; } = Color.FromArgb(96, 104, 122);
        public static Color Accent { get; set; } = Color.FromArgb(124, 92, 255);
        public static Color AccentHover { get; set; } = Color.FromArgb(144, 116, 255);
        public static Color AccentPressed { get; set; } = Color.FromArgb(104, 74, 226);
        public static Color AccentDim { get; set; } = Color.FromArgb(42, 34, 74);
        public static Color Teal { get; set; } = Color.FromArgb(51, 214, 192);
        public static Color TealDim { get; set; } = Color.FromArgb(20, 54, 51);
        public static Color Amber { get; set; } = Color.FromArgb(245, 178, 66);
        public static Color Red { get; set; } = Color.FromArgb(242, 92, 92);
        public static Color RedDim { get; set; } = Color.FromArgb(60, 28, 32);
        public static Color Green { get; set; } = Color.FromArgb(74, 209, 130);

        /// <summary>Applies custom theme colors from settings ("#RRGGBB"). Missing or invalid values keep the current color.</summary>
        public static void Apply(ThemeSettings theme)
        {
            if (theme == null) return;
            var background = ParseColor(theme.Background);
            if (background.HasValue) Background = background.Value;
            var surface = ParseColor(theme.Surface);
            if (surface.HasValue) Surface = surface.Value;
            var border = ParseColor(theme.Border);
            if (border.HasValue) Border = border.Value;
            var text = ParseColor(theme.Text);
            if (text.HasValue) Text = text.Value;
            var accent = ParseColor(theme.Accent);
            if (accent.HasValue) Accent = accent.Value;
        }

        private static System.Drawing.Color? ParseColor(string hex)
        {
            if (string.IsNullOrWhiteSpace(hex)) return null;
            int value;
            try { value = Convert.ToInt32(hex.Trim().TrimStart('#'), 16); }
            catch { return null; }
            return System.Drawing.Color.FromArgb((value >> 16) & 255, (value >> 8) & 255, value & 255);
        }

        public static Font Body(float size = 9f, FontStyle style = FontStyle.Regular)
        {
            return new Font("Segoe UI", size, style, GraphicsUnit.Point);
        }

        public static Font Heading(float size = 20f)
        {
            return new Font("Segoe UI Semibold", size, FontStyle.Regular, GraphicsUnit.Point);
        }

        public static Font Title(float size = 12f)
        {
            return new Font("Segoe UI Semibold", size, FontStyle.Regular, GraphicsUnit.Point);
        }

        public static GraphicsPath RoundedRect(Rectangle bounds, int radius)
        {
            var path = new GraphicsPath();
            int diameter = Math.Max(1, radius * 2);
            if (diameter > bounds.Width) diameter = bounds.Width;
            if (diameter > bounds.Height) diameter = bounds.Height;
            var arc = new Rectangle(bounds.Location, new Size(diameter, diameter));

            path.AddArc(arc, 180, 90);
            arc.X = bounds.Right - diameter;
            path.AddArc(arc, 270, 90);
            arc.Y = bounds.Bottom - diameter;
            path.AddArc(arc, 0, 90);
            arc.X = bounds.Left;
            path.AddArc(arc, 90, 90);
            path.CloseFigure();
            return path;
        }

        public static void Prepare(Graphics graphics)
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        }

        public static Color WithAlpha(Color color, int alpha)
        {
            return Color.FromArgb(alpha, color.R, color.G, color.B);
        }
    }
}
