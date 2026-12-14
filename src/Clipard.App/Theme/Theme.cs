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

        /// <summary>Smooth UI motion on/off (from UiSettings.AnimationsEnabled).</summary>
        public static bool AnimationsEnabled { get; set; } = true;

        private sealed class Palette
        {
            public Color Background, Sidebar, Surface, SurfaceAlt, SurfaceHover, Border, BorderStrong;
            public Color Text, TextMuted, TextFaint, Accent, AccentHover, AccentPressed, AccentDim;
            public Color Teal, TealDim, Amber, Red, RedDim, Green;
        }

        private static Color C(int r, int g, int b) => Color.FromArgb(r, g, b);

        /// <summary>Ready-made looks. "Obsidian" is the original Clipard dark palette.</summary>
        private static readonly System.Collections.Generic.Dictionary<string, Palette> Presets =
            new System.Collections.Generic.Dictionary<string, Palette>
            {
                ["Obsidian"] = new Palette
                {
                    Background = C(10, 12, 16), Sidebar = C(13, 16, 22), Surface = C(18, 21, 29),
                    SurfaceAlt = C(24, 28, 38), SurfaceHover = C(31, 36, 49), Border = C(36, 42, 56),
                    BorderStrong = C(52, 60, 78), Text = C(232, 235, 242), TextMuted = C(138, 146, 164),
                    TextFaint = C(96, 104, 122), Accent = C(124, 92, 255), AccentHover = C(144, 116, 255),
                    AccentPressed = C(104, 74, 226), AccentDim = C(42, 34, 74), Teal = C(51, 214, 192),
                    TealDim = C(20, 54, 51), Amber = C(245, 178, 66), Red = C(242, 92, 92),
                    RedDim = C(60, 28, 32), Green = C(74, 209, 130)
                },
                ["Ocean"] = new Palette
                {
                    Background = C(7, 17, 26), Sidebar = C(9, 21, 33), Surface = C(12, 27, 40),
                    SurfaceAlt = C(16, 35, 51), SurfaceHover = C(22, 46, 66), Border = C(27, 54, 76),
                    BorderStrong = C(40, 74, 102), Text = C(226, 240, 248), TextMuted = C(130, 162, 182),
                    TextFaint = C(90, 118, 140), Accent = C(45, 156, 219), AccentHover = C(74, 177, 235),
                    AccentPressed = C(33, 130, 190), AccentDim = C(18, 48, 70), Teal = C(45, 212, 191),
                    TealDim = C(16, 52, 50), Amber = C(245, 178, 66), Red = C(242, 92, 92),
                    RedDim = C(60, 28, 32), Green = C(74, 209, 130)
                },
                ["Forest"] = new Palette
                {
                    Background = C(9, 16, 12), Sidebar = C(11, 20, 15), Surface = C(15, 25, 19),
                    SurfaceAlt = C(20, 33, 25), SurfaceHover = C(27, 43, 33), Border = C(33, 52, 41),
                    BorderStrong = C(48, 72, 58), Text = C(230, 241, 233), TextMuted = C(134, 160, 144),
                    TextFaint = C(94, 118, 104), Accent = C(63, 174, 106), AccentHover = C(88, 193, 126),
                    AccentPressed = C(48, 148, 89), AccentDim = C(22, 50, 36), Teal = C(74, 222, 158),
                    TealDim = C(18, 54, 42), Amber = C(245, 191, 66), Red = C(242, 92, 92),
                    RedDim = C(60, 28, 32), Green = C(96, 220, 140)
                },
                ["Sunset"] = new Palette
                {
                    Background = C(20, 12, 16), Sidebar = C(25, 15, 20), Surface = C(32, 19, 26),
                    SurfaceAlt = C(42, 25, 34), SurfaceHover = C(54, 33, 44), Border = C(66, 40, 54),
                    BorderStrong = C(88, 56, 74), Text = C(245, 232, 238), TextMuted = C(178, 142, 158),
                    TextFaint = C(134, 106, 120), Accent = C(235, 110, 92), AccentHover = C(245, 134, 114),
                    AccentPressed = C(212, 92, 76), AccentDim = C(70, 36, 38), Teal = C(64, 210, 196),
                    TealDim = C(20, 54, 51), Amber = C(250, 186, 74), Red = C(244, 96, 96),
                    RedDim = C(63, 29, 33), Green = C(86, 214, 138)
                },
                ["Light"] = new Palette
                {
                    Background = C(242, 244, 248), Sidebar = C(232, 236, 242), Surface = C(255, 255, 255),
                    SurfaceAlt = C(238, 241, 246), SurfaceHover = C(226, 231, 240), Border = C(205, 212, 224),
                    BorderStrong = C(178, 188, 204), Text = C(28, 33, 45), TextMuted = C(94, 104, 122),
                    TextFaint = C(128, 138, 156), Accent = C(99, 78, 230), AccentHover = C(118, 98, 240),
                    AccentPressed = C(86, 66, 205), AccentDim = C(224, 218, 250), Teal = C(20, 168, 150),
                    TealDim = C(206, 240, 234), Amber = C(196, 132, 26), Red = C(216, 62, 62),
                    RedDim = C(250, 226, 226), Green = C(32, 168, 96)
                }
            };

        /// <summary>
        /// Applies the named preset, then any custom "#RRGGBB" overrides.
        /// Empty/invalid override fields keep the preset color for that part,
        /// so switching presets always fully resets the look.
        /// </summary>
        public static void Apply(ThemeSettings theme)
        {
            if (theme == null) return;
            Palette palette;
            if (theme.Preset == null || !Presets.TryGetValue(theme.Preset, out palette))
            {
                palette = Presets["Obsidian"];
            }
            Background = palette.Background; Sidebar = palette.Sidebar; Surface = palette.Surface;
            SurfaceAlt = palette.SurfaceAlt; SurfaceHover = palette.SurfaceHover; Border = palette.Border;
            BorderStrong = palette.BorderStrong; Text = palette.Text; TextMuted = palette.TextMuted;
            TextFaint = palette.TextFaint; Accent = palette.Accent; AccentHover = palette.AccentHover;
            AccentPressed = palette.AccentPressed; AccentDim = palette.AccentDim; Teal = palette.Teal;
            TealDim = palette.TealDim; Amber = palette.Amber; Red = palette.Red; RedDim = palette.RedDim;
            Green = palette.Green;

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

        /// <summary>Snapshot of the live palette, for remapping already-created controls after a theme change.</summary>
        public static Color[] PaletteSnapshot()
        {
            return new[] { Background, Sidebar, Surface, SurfaceAlt, SurfaceHover, Border, BorderStrong,
                           Text, TextMuted, TextFaint, Accent, AccentHover, AccentPressed, AccentDim,
                           Teal, TealDim, Amber, Red, RedDim, Green };
        }

        private static System.Drawing.Color? ParseColor(string hex)
        {
            if (string.IsNullOrWhiteSpace(hex)) return null;
            int value;
            try { value = Convert.ToInt32(hex.Trim().TrimStart('#'), 16); }
            catch { return null; }
            return System.Drawing.Color.FromArgb((value >> 16) & 255, (value >> 8) & 255, value & 255);
        }

        // Premium type stack: Segoe UI Variable (Windows 11) when present,
        // classic Segoe UI otherwise. Resolved once; the family list is the
        // only reliable way to know what GDI+ will actually substitute.
        private static string _bodyFamily;
        private static string _semiboldFamily;

        private static string ResolveFamily(params string[] candidates)
        {
            try
            {
                var available = new System.Collections.Generic.HashSet<string>();
                foreach (var family in FontFamily.Families) available.Add(family.Name);
                foreach (var candidate in candidates)
                {
                    if (available.Contains(candidate)) return candidate;
                }
            }
            catch { }
            return "Segoe UI";
        }

        private static string BodyFamily => _bodyFamily ?? (_bodyFamily = ResolveFamily("Segoe UI Variable Text", "Segoe UI Variable", "Segoe UI"));
        private static string SemiboldFamily => _semiboldFamily ?? (_semiboldFamily = ResolveFamily("Segoe UI Semibold", "Segoe UI Variable Semibold", "Segoe UI"));

        public static Font Body(float size = 9f, FontStyle style = FontStyle.Regular)
        {
            return new Font(BodyFamily, size, style, GraphicsUnit.Point);
        }

        public static Font Heading(float size = 20f)
        {
            return new Font(SemiboldFamily, size, FontStyle.Regular, GraphicsUnit.Point);
        }

        public static Font Title(float size = 12f)
        {
            return new Font(SemiboldFamily, size, FontStyle.Regular, GraphicsUnit.Point);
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

        /// <summary>
        /// Clips a control to its rounded rectangle so its square corners
        /// never paint over the surface beneath it (the visible "box" behind
        /// rounded buttons). Call on resize and when the radius changes.
        /// </summary>
        public static void RoundRegion(Control control, int radius)
        {
            if (control == null || control.Width <= 0 || control.Height <= 0) return;
            var old = control.Region;
            using (var path = RoundedRect(new Rectangle(0, 0, control.Width, control.Height), radius))
            {
                control.Region = new Region(path);
            }
            if (old != null) old.Dispose();
        }

        public static void Prepare(Graphics graphics)
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.CompositingQuality = CompositingQuality.HighQuality;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        }

        public static Color WithAlpha(Color color, int alpha)
        {
            return Color.FromArgb(alpha, color.R, color.G, color.B);
        }
    }
}
