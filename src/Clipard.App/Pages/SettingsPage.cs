using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Clipard.App.Controls;
using Clipard.Capture;
using Clipard.Core;
using Clipard.Core.Models;
using Clipard.Core.Services;

namespace Clipard.App.Pages
{
    /// <summary>
    /// All advanced options, grouped into plain sections. Every change is saved
    /// immediately; the encoder plan on the Home page updates with it.
    /// </summary>
    public sealed class SettingsPage : PageBase
    {
        private readonly SettingsService _settings;
        private readonly StudioController _studio;
        private bool _loading;

        private ToggleSwitch _cursor;
        private ToggleSwitch _border;
        private ToggleSwitch _background;
        private DarkNumber _bufferSeconds;
        private DarkNumber _memoryBudget;
        private Label _estimate;

        private DarkSelect _captureFps;
        private Label _baseResolution;
        private DarkSelect _outputResolution;
        private DarkSelect _fpsPreset;
        private DarkSelect _downscaleFilter;

        private DarkSelect _colorFormat;
        private DarkSelect _colorSpace;
        private DarkSelect _colorRange;

        private DarkSelect _backend;
        private DarkSelect _codec;
        private DarkSelect _quality;
        private DarkNumber _bitrate;
        private DarkNumber _frameRate;
        private DarkNumber _keyframe;

        private TextBox _folder;
        private TextBox _pattern;

        private TextBox _themeBackground;
        private TextBox _themeSurface;
        private TextBox _themeBorder;
        private TextBox _themeText;
        private TextBox _themeAccent;

        public SettingsPage(SettingsService settings, StudioController studio)
        {
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _studio = studio ?? throw new ArgumentNullException(nameof(studio));

            var header = new Panel { Height = 64, BackColor = Theme.Theme.Background };
            var title = Heading("Settings");
            title.Location = new Point(0, 0);
            var subtitle = Label("Capture, video, colour, encoding and output. Changes apply immediately.",
                9f, Theme.Theme.TextMuted);
            subtitle.Location = new Point(2, 38);
            header.Controls.Add(title);
            header.Controls.Add(subtitle);
            Add(header, 10);

            Add(BuildCaptureSection());
            Add(BuildVideoSection());
            Add(BuildColorSection());
            Add(BuildThemeSection());
            Add(BuildEncodingSection());
            Add(BuildOutputSection());
            Add(BuildMaintenanceSection());

            LoadFromSettings();
        }

        private CardPanel Section(string title, string subtitle, params Control[] rows)
        {
            var header = new SectionHeader(title, subtitle) { Location = new Point(20, 18) };
            var card = new CardPanel
            {
                Padding = new Padding(20),
                Height = 20 + header.Height + 12 + rows.Length * 58 + 6
            };
            card.Controls.Add(header);

            int y = 18 + header.Height + 12;
            foreach (var row in rows)
            {
                row.Location = new Point(20, y);
                row.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
                card.Controls.Add(row);
                y += 58;
            }

            card.Resize += (sender, args) =>
            {
                header.Width = card.Width - 40;
                foreach (var row in rows) row.Width = card.Width - 40;
            };
            return card;
        }

        private Control BuildCaptureSection()
        {
            _cursor = new ToggleSwitch();
            _cursor.CheckedChanged += (sender, args) => Apply(s => s.Capture.CaptureCursor = _cursor.Checked);

            _border = new ToggleSwitch();
            _border.CheckedChanged += (sender, args) => Apply(s => s.Capture.CaptureBorder = _border.Checked);

            _background = new ToggleSwitch();
            _background.CheckedChanged += (sender, args) => Apply(s => s.Ui.RunInBackground = _background.Checked);

            _captureFps = DropDown(170, "Source (unlimited)", "30 fps", "60 fps", "120 fps", "144 fps", "240 fps");
            _captureFps.SelectedIndexChanged += (sender, args) =>
            {
                if (_loading) return;
                int[] rates = { 0, 30, 60, 120, 144, 240 };
                int rate = rates[Math.Max(0, Math.Min(rates.Length - 1, _captureFps.SelectedIndex))];
                Apply(s => s.Capture.TargetFrameRate = rate);
                UpdateEstimate();
            };

            _bufferSeconds = Number(5, 300, 30);
            _bufferSeconds.ValueChanged += (sender, args) =>
            {
                Apply(s => s.Replay.BufferSeconds = (int)_bufferSeconds.Value);
                UpdateEstimate();
            };

            _memoryBudget = Number(128, 8192, 1024, 128);
            _memoryBudget.ValueChanged += (sender, args) =>
            {
                Apply(s => s.Replay.MemoryBudgetMb = (int)_memoryBudget.Value);
                UpdateEstimate();
            };

            _estimate = Label("", 8.5f, Theme.Theme.TextMuted);

            return Section("Capture and replay buffer",
                "How much recent gameplay stays in memory, and what gets drawn into it.",
                new SettingRow("Capture the mouse cursor", "Show the pointer in clips.", _cursor),
                new SettingRow("Capture window border", "Include the yellow capture outline when Windows allows it.", _border),
                new SettingRow("Run in background", "Closing or minimizing hides Clipard to the tray. Hotkeys keep working.", _background),
                new SettingRow("Capture frame rate", "Frames above this rate are skipped.", _captureFps),
                new SettingRow("Replay length", "Seconds kept for instant clips.", _bufferSeconds),
                new SettingRow("Memory budget", "Hard ceiling in megabytes; the newest frames win.", _memoryBudget),
                new SettingRow("Estimated retention", "At your current capture size.", _estimate));
        }

        // OBS-style Video settings: base (source) size, output size, downscale
        // filter and output frame rate.
        private Control BuildVideoSection()
        {
            _baseResolution = Label("1920 × 1080 (capture size)", 9f, Theme.Theme.Text);

            _outputResolution = DropDown(190,
                "Source (100%)", "1920 × 1080", "1366 × 768", "1280 × 720", "854 × 480", "Scale 75%", "Scale 50%");
            _outputResolution.SelectedIndexChanged += (sender, args) =>
            {
                if (_loading) return;
                Apply(s =>
                {
                    switch (Math.Max(0, _outputResolution.SelectedIndex))
                    {
                        case 1: s.Encoding.OutputWidth = 1920; s.Encoding.OutputHeight = 1080; break;
                        case 2: s.Encoding.OutputWidth = 1366; s.Encoding.OutputHeight = 768; break;
                        case 3: s.Encoding.OutputWidth = 1280; s.Encoding.OutputHeight = 720; break;
                        case 4: s.Encoding.OutputWidth = 854; s.Encoding.OutputHeight = 480; break;
                        case 5: s.Encoding.OutputWidth = 0; s.Encoding.OutputHeight = 0; s.Encoding.ResolutionScalePercent = 75; break;
                        case 6: s.Encoding.OutputWidth = 0; s.Encoding.OutputHeight = 0; s.Encoding.ResolutionScalePercent = 50; break;
                        default: s.Encoding.OutputWidth = 0; s.Encoding.OutputHeight = 0; s.Encoding.ResolutionScalePercent = 100; break;
                    }
                });
            };

            _downscaleFilter = DropDown(150, "Bilinear", "Bicubic", "Lanczos");
            _downscaleFilter.SelectedIndexChanged += (sender, args) =>
            {
                if (_loading) return;
                Apply(s => s.Encoding.DownscaleFilter = (DownscaleFilter)Math.Max(0, _downscaleFilter.SelectedIndex));
            };

            _frameRate = Number(15, 240, 60);
            _frameRate.ValueChanged += (sender, args) => Apply(s => s.Encoding.FrameRate = (int)_frameRate.Value);

            _fpsPreset = DropDown(110, "30 fps", "60 fps", "120 fps", "144 fps", "240 fps");
            _fpsPreset.SelectedIndexChanged += (sender, args) =>
            {
                if (_loading) return;
                int[] rates = { 30, 60, 120, 144, 240 };
                _frameRate.Value = rates[Math.Max(0, Math.Min(rates.Length - 1, _fpsPreset.SelectedIndex))];
            };

            // Explicit size/positions: an AutoSize flow panel reports the wrong
            // height when SettingRow first positions the editor, which pushed
            // this row's controls below the card edge.
            var fpsEditor = new Panel
            {
                Width = _fpsPreset.Width + 8 + _frameRate.Width,
                Height = 32,
                BackColor = Theme.Theme.Surface,
                Margin = new Padding(0)
            };
            _fpsPreset.Location = new Point(0, 0);
            _frameRate.Location = new Point(_fpsPreset.Width + 8, 1);
            fpsEditor.Controls.Add(_fpsPreset);
            fpsEditor.Controls.Add(_frameRate);

            return Section("Video",
                "Output size fits the chosen box, keeping aspect ratio. Source keeps full size.",
                new SettingRow("Base (capture) resolution", "The size Windows hands us for the selected window or display.", _baseResolution),
                new SettingRow("Output resolution", "Source (100%) is sharpest. Smaller sizes can look soft full-screen and are never enlarged past the capture.", _outputResolution),
                new SettingRow("Downscale filter", "Sharper filters cost a little more while saving or recording.", _downscaleFilter),
                new SettingRow("Output frame rate", "Frames per second written to the file. Preset or type a value.", fpsEditor));
        }

        // OBS-style colour settings: format, colour space and range. Applied to
        // the conversion when capture starts and signalled in the MP4 stream.
        private Control BuildColorSection()
        {
            _colorFormat = DropDown(150, "NV12", "I420");
            _colorFormat.SelectedIndexChanged += (sender, args) =>
            {
                if (_loading) return;
                var format = _colorFormat.SelectedIndex == 1 ? ColorFormat.I420 : ColorFormat.NV12;
                Apply(s => { s.Encoding.ColorFormat = format; s.Capture.ColorFormat = format; });
            };

            _colorSpace = DropDown(150, "Rec. 709", "Rec. 601");
            _colorSpace.SelectedIndexChanged += (sender, args) =>
            {
                if (_loading) return;
                var space = _colorSpace.SelectedIndex == 1 ? ColorSpace.BT601 : ColorSpace.BT709;
                Apply(s => { s.Encoding.ColorSpace = space; s.Capture.ColorSpace = space; });
            };

            _colorRange = DropDown(170, "Limited (Partial)", "Full");
            _colorRange.SelectedIndexChanged += (sender, args) =>
            {
                if (_loading) return;
                var range = _colorRange.SelectedIndex == 1 ? ColorRange.Full : ColorRange.Limited;
                Apply(s => { s.Encoding.ColorRange = range; s.Capture.ColorRange = range; });
            };

            return Section("Color",
                "Rec. 709 + Limited is the HD standard.",
                new SettingRow("Color format", "Captured-frame layout. I420 is converted to NV12 for hardware encoders.", _colorFormat),
                new SettingRow("Color space", "Rec. 709 for HD sources; Rec. 601 for older SD material.", _colorSpace),
                new SettingRow("Color range", "Limited keeps broadcast black levels; Full uses the whole 0-255 range.", _colorRange));
        }

        private Control BuildThemeSection()
        {
            var background = TextField(140);
            _themeBackground = background;
            background.TextChanged += (sender, args) => ApplyTheme(s => s.Theme.Background = background.Text);

            var surface = TextField(140);
            _themeSurface = surface;
            surface.TextChanged += (sender, args) => ApplyTheme(s => s.Theme.Surface = surface.Text);

            var border = TextField(140);
            _themeBorder = border;
            border.TextChanged += (sender, args) => ApplyTheme(s => s.Theme.Border = border.Text);

            var text = TextField(140);
            _themeText = text;
            text.TextChanged += (sender, args) => ApplyTheme(s => s.Theme.Text = text.Text);

            var accent = TextField(140);
            _themeAccent = accent;
            accent.TextChanged += (sender, args) => ApplyTheme(s => s.Theme.Accent = accent.Text);

            return Section("Theme",
                "Custom interface colors as #RRGGBB. Empty keeps the built-in color.",
                new SettingRow("Background", "Main window background.", background),
                new SettingRow("Surface", "Cards and panels.", surface),
                new SettingRow("Border", "Lines and outlines.", border),
                new SettingRow("Text", "Label and value text.", text),
                new SettingRow("Accent", "Buttons and highlights.", accent));
        }

        private Control BuildEncodingSection()
        {
            _backend = DropDown(180, "Auto (best available)", "NVIDIA NVENC", "AMD AMF", "Intel Quick Sync", "Software only");
            _backend.SelectedIndexChanged += (sender, args) =>
            {
                if (_loading) return;
                var backend = (EncoderBackend)Math.Max(0, _backend.SelectedIndex);
                Apply(s => s.Encoding.Backend = backend);
            };

            _codec = DropDown(150, "H.264", "HEVC (H.265)");
            _codec.SelectedIndexChanged += (sender, args) =>
            {
                if (_loading) return;
                Apply(s => s.Encoding.Codec = _codec.SelectedIndex == 1 ? VideoCodec.Hevc : VideoCodec.H264);
            };

            _quality = DropDown(150, "Fast", "Balanced", "High", "Ultra");
            _quality.SelectedIndexChanged += (sender, args) =>
            {
                if (_loading) return;
                Apply(s => s.Encoding.Quality = (QualityPreset)Math.Max(0, _quality.SelectedIndex));
            };

            _bitrate = Number(2000, 200000, 40000, 1000);
            _bitrate.ValueChanged += (sender, args) => Apply(s => s.Encoding.BitrateKbps = (int)_bitrate.Value);

            _keyframe = Number(1, 10, 2);
            _keyframe.ValueChanged += (sender, args) => Apply(s => s.Encoding.KeyframeIntervalSeconds = (int)_keyframe.Value);

            return Section("Encoding",
                "Bitrate is in kilobits per second. Quality presets adjust it slightly up or down.",
                new SettingRow("Preferred encoder", "Hardware is used first; software is the fallback.", _backend),
                new SettingRow("Codec", "HEVC needs a hardware encoder that supports it.", _codec),
                new SettingRow("Quality preset", "Fast trades detail for lower load.", _quality),
                new SettingRow("Bitrate (kbps)", "Higher means sharper and larger files.", _bitrate),
                new SettingRow("Keyframe interval", "Seconds between keyframes.", _keyframe));
        }

        private Control BuildOutputSection()
        {
            _folder = TextField(320);
            _folder.Leave += (sender, args) => Apply(s => s.Output.Folder = _folder.Text);
            var browse = Button("Browse", FlatButtonStyle.Ghost, 84);
            browse.Height = 28;
            browse.Click += (sender, args) => BrowseFolder();

            var folderEditor = new Panel
            {
                Width = _folder.Width + 8 + browse.Width,
                Height = 32,
                BackColor = Theme.Theme.Surface,
                Margin = new Padding(0)
            };
            _folder.Location = new Point(0, 2);
            browse.Location = new Point(_folder.Width + 8, 1);
            folderEditor.Controls.Add(_folder);
            folderEditor.Controls.Add(browse);

            _pattern = TextField(320);
            _pattern.TextChanged += (sender, args) => Apply(s => s.Output.FileNamePattern = _pattern.Text);

            return Section("Output",
                "Where clips go and what they are called. Tokens: {date} and {time}.",
                new SettingRow("Clip folder", "Created automatically if it does not exist.", folderEditor),
                new SettingRow("File name pattern", "For example: Clipard {date} {time}", _pattern));
        }

        private Control BuildMaintenanceSection()
        {
            var openSettings = Button("Open settings folder", FlatButtonStyle.Subtle, 170);
            openSettings.Click += (sender, args) => OpenFolder(AppInfo.DataFolder);

            var openLogs = Button("Open logs", FlatButtonStyle.Subtle, 120);
            openLogs.Click += (sender, args) => OpenFolder(AppInfo.LogFolder);

            var reset = Button("Reset to defaults", FlatButtonStyle.Danger, 150);
            reset.Click += (sender, args) => ResetDefaults();

            var buttons = Row(openSettings, openLogs, reset);
            var hotkey = new Pill { Text = "CTRL + ALT + C" };
            hotkey.SetColors(Theme.Theme.TealDim, Theme.Theme.Teal);
            var recordKey = new Pill { Text = "CTRL + ALT + R" };
            recordKey.SetColors(Theme.Theme.SurfaceAlt, Theme.Theme.TextMuted);

            return Section("Maintenance",
                "Everyday tools. Hotkeys work while Clipard is running.",
                new SettingRow("Instant clip hotkey", "Saves the replay buffer while capture is armed.", hotkey),
                new SettingRow("Record toggle hotkey", "Starts or stops a recording.", recordKey),
                new SettingRow("Folders & reset", "Settings live in %LOCALAPPDATA%\\Clipard.", buttons));
        }

        private void BrowseFolder()
        {
            using (var dialog = new FolderBrowserDialog())
            {
                dialog.Description = "Choose where Clipard saves clips";
                dialog.SelectedPath = _settings.Current.Output.Folder;
                if (dialog.ShowDialog(FindForm()) == DialogResult.OK)
                {
                    _folder.Text = dialog.SelectedPath;
                    Apply(s => s.Output.Folder = dialog.SelectedPath);
                }
            }
        }

        private void ResetDefaults()
        {
            if (MessageBox.Show(FindForm(),
                    "Reset every setting to its default value?",
                    "Clipard",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question) != DialogResult.Yes)
            {
                return;
            }

            var defaults = new AppSettings().Normalize();
            _settings.Update(s =>
            {
                s.Capture = defaults.Capture;
                s.Encoding = defaults.Encoding;
                s.Replay = defaults.Replay;
                s.Output = defaults.Output;
                s.Ui = defaults.Ui;
                s.Theme = defaults.Theme;
            });
            LoadFromSettings();
        }

        private void ApplyTheme(Action<AppSettings> change)
        {
            Apply(change);
            Theme.Theme.Apply(_settings.Current.Theme);
        }

        private void Apply(Action<AppSettings> change)
        {
            if (_loading) return;
            _settings.Update(change);
        }

        private void LoadFromSettings()
        {
            _loading = true;
            try
            {
                var settings = _settings.Current;
                _cursor.Checked = settings.Capture.CaptureCursor;
                _border.Checked = settings.Capture.CaptureBorder;
                _background.Checked = settings.Ui.RunInBackground;
                _bufferSeconds.Value = Clamp(_bufferSeconds, settings.Replay.BufferSeconds);
                _memoryBudget.Value = Clamp(_memoryBudget, settings.Replay.MemoryBudgetMb);

                _captureFps.SelectedIndex = settings.Capture.TargetFrameRate switch
                {
                    30 => 1,
                    120 => 3,
                    144 => 4,
                    240 => 5,
                    0 => 0,
                    _ => 2
                };

                _outputResolution.SelectedIndex =
                    settings.Encoding.OutputWidth == 1920 && settings.Encoding.OutputHeight == 1080 ? 1 :
                    settings.Encoding.OutputWidth == 1366 && settings.Encoding.OutputHeight == 768 ? 2 :
                    settings.Encoding.OutputWidth == 1280 && settings.Encoding.OutputHeight == 720 ? 3 :
                    settings.Encoding.OutputWidth == 854 && settings.Encoding.OutputHeight == 480 ? 4 :
                    settings.Encoding.OutputWidth == 0 && settings.Encoding.ResolutionScalePercent == 75 ? 5 :
                    settings.Encoding.OutputWidth == 0 && settings.Encoding.ResolutionScalePercent == 50 ? 6 : 0;
                _downscaleFilter.SelectedIndex = (int)settings.Encoding.DownscaleFilter;
                _frameRate.Value = Clamp(_frameRate, settings.Encoding.FrameRate);
                _fpsPreset.SelectedIndex = settings.Encoding.FrameRate switch
                {
                    30 => 0,
                    120 => 2,
                    144 => 3,
                    240 => 4,
                    _ => 1
                };

                _colorFormat.SelectedIndex = settings.Encoding.ColorFormat == ColorFormat.I420 ? 1 : 0;
                _colorSpace.SelectedIndex = settings.Encoding.ColorSpace == ColorSpace.BT601 ? 1 : 0;
                _colorRange.SelectedIndex = settings.Encoding.ColorRange == ColorRange.Full ? 1 : 0;

                _backend.SelectedIndex = (int)settings.Encoding.Backend;
                _codec.SelectedIndex = settings.Encoding.Codec == VideoCodec.Hevc ? 1 : 0;
                _quality.SelectedIndex = (int)settings.Encoding.Quality;
                _bitrate.Value = Clamp(_bitrate, settings.Encoding.BitrateKbps);
                _keyframe.Value = Clamp(_keyframe, settings.Encoding.KeyframeIntervalSeconds);

                _folder.Text = settings.Output.Folder;
                _pattern.Text = settings.Output.FileNamePattern;

                _themeBackground.Text = settings.Theme.Background ?? string.Empty;
                _themeSurface.Text = settings.Theme.Surface ?? string.Empty;
                _themeBorder.Text = settings.Theme.Border ?? string.Empty;
                _themeText.Text = settings.Theme.Text ?? string.Empty;
                _themeAccent.Text = settings.Theme.Accent ?? string.Empty;
            }
            finally
            {
                _loading = false;
            }
            UpdateEstimate();
        }

        private void UpdateEstimate()
        {
            if (_estimate == null) return;
            int width = _studio.CaptureWidth > 0 ? _studio.CaptureWidth : 1920;
            int height = _studio.CaptureHeight > 0 ? _studio.CaptureHeight : 1080;
            int fps = _settings.Current.Capture.TargetFrameRate > 0
                ? _settings.Current.Capture.TargetFrameRate
                : _settings.Current.Encoding.FrameRate;
            long budget = (long)_memoryBudget.Value * 1024 * 1024;
            double seconds = ReplayBuffer.EstimateSeconds(width, height, fps, budget);
            _estimate.Text = "About " + seconds.ToString("0") + " s at " + width + " × " + height + " and " + fps + " fps";
            if (_baseResolution != null)
            {
                _baseResolution.Text = width + " × " + height +
                    (_studio.CaptureWidth > 0 ? " (armed capture)" : " (example until capture starts)");
            }
        }

        private static decimal Clamp(DarkNumber control, decimal value)
        {
            return Math.Max(control.Minimum, Math.Min(control.Maximum, value));
        }

        private static DarkNumber Number(int min, int max, int value, int step = 1, int width = 110)
        {
            var number = new DarkNumber
            {
                Minimum = min,
                Maximum = max,
                Increment = step,
                Width = width,
                Height = 30
            };
            number.Value = Math.Max(min, Math.Min(max, value));
            return number;
        }

        private static DarkSelect DropDown(int width, params string[] items)
        {
            var combo = new DarkSelect { Width = width, Height = 32 };
            combo.Items.AddRange(items);
            combo.SelectedIndex = 0;
            return combo;
        }

        private static TextBox TextField(int width)
        {
            return new TextBox
            {
                Width = width,
                Height = 26,
                BackColor = Theme.Theme.SurfaceAlt,
                ForeColor = Theme.Theme.Text,
                BorderStyle = BorderStyle.FixedSingle,
                Font = Theme.Theme.Body(9f)
            };
        }

        private static void OpenFolder(string folder)
        {
            try
            {
                Directory.CreateDirectory(folder);
                Process.Start(new ProcessStartInfo { FileName = folder, UseShellExecute = true });
            }
            catch
            {
                // Nothing useful to add here; the path is shown in the row.
            }
        }
    }
}
